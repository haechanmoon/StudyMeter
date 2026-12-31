#Requires -Version 7.0
# This exercises the default user profile paths on a disposable runner only.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$AppPath,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][ValidateSet('x64','arm64')][string]$Arch
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Installer smoke tests require a disposable GitHub-hosted Windows runner.'
}
$root = Join-Path $env:LOCALAPPDATA 'Programs\StudyMeter'
$exe = Join-Path $root "StudyMeter-Windows-$Arch.exe"
$remove = Join-Path $root 'unins000.exe'
$registered = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\StudyMeter.Windows_is1'
$start = Join-Path ([Environment]::GetFolderPath('Programs','Create')) 'StudyMeter.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory','Create')) 'StudyMeter.lnk'
$data = Join-Path $env:LOCALAPPDATA 'StudyMeter'
$history = Join-Path $data 'History\Days'
foreach ($path in $root,$registered,$start,$desktop,$data) {
    if (Test-Path -LiteralPath $path) { throw 'Refusing to touch an existing StudyMeter installation or profile.' }
}

function Invoke-StudyMeterWizard {
    param([string]$File, [string[]]$Options = @(), [switch]$Blocked)
    $flags = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-') + $Options
    $process = Start-Process -FilePath $File -ArgumentList $flags -Wait -PassThru
    if (-not $Blocked -and $process.ExitCode -ne 0) {
        throw "Unexpected wizard exit code $($process.ExitCode)"
    }
}
function Assert-ShortcutTarget([string]$Link) {
    if (!(Test-Path -LiteralPath $Link)) { throw "Missing shortcut $Link" }
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($Link)
    if ($shortcut.TargetPath -ne $exe -or $shortcut.WorkingDirectory -ne $root -or $shortcut.Arguments) {
        throw "Incorrect shortcut $Link"
    }
}
function Assert-StudyMeterInstall {
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $expected) { throw 'The app payload changed.' }
    if (!(Test-Path -LiteralPath $remove)) { throw 'Uninstaller missing.' }
    $entry = Get-ItemProperty -LiteralPath $registered
    if ($entry.DisplayVersion -ne $Version -or $entry.DisplayName -ne 'StudyMeter' -or
        $entry.UninstallString.Trim('"') -ne $remove) { throw 'Missing Windows Settings entry.' }
    Assert-ShortcutTarget $start
    if ((Get-FileHash -LiteralPath $sample).Hash -ne $baseline) { throw 'The synthetic history changed.' }
}
function Assert-StudyMeterRemoved {
    foreach ($path in $exe,$registered,$start,$desktop,$remove) {
        if (Test-Path -LiteralPath $path) { throw "Uninstall left $path" }
    }
    if ((Get-FileHash -LiteralPath $sample).Hash -ne $baseline) { throw 'Uninstall changed history.' }
}

$expected = (Get-FileHash -LiteralPath $AppPath).Hash
$null = New-Item -ItemType Directory -Path $history -Force
$sample = Join-Path $history '2000-01-01.json'
Set-Content -LiteralPath $sample -Value '{"Rows":[]}' -Encoding utf8NoBOM
$baseline = (Get-FileHash -LiteralPath $sample).Hash
$fixture = [IO.Directory]::CreateTempSubdirectory('StudyMeter-prior-').FullName
$loginName = 'StudyMeter.Windows'
$owned = '"{0}" --background' -f $exe
$portable = '"{0}\StudyMeter-Windows-{1}.exe" --background' -f $fixture,$Arch
$login = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
$testEntry = $false
try {
    if ($login.GetValueNames() -contains $loginName) { throw 'Refusing to touch an existing login entry.' }
    # A native apphost with an older version resource replaces the installed
    # payload only in the fixture. No app, account or sensor process is started.
    $project = Join-Path $PSScriptRoot '..\UpdateSmoke\UpdateSmoke.csproj'
    $prior = Join-Path $fixture 'prior'
    dotnet publish $project -c Release -r "win-$Arch" --self-contained false --artifacts-path "$fixture\build" -o $prior '-p:FileVersion=2.0.0.1' '-p:AssemblyVersion=2.0.0.1'
    if ($LASTEXITCODE -ne 0) { throw 'Could not build earlier application fixture.' }

    $running = [Threading.Mutex]::new($false,'Local\StudyMeter.Windows.2')
    try {
        Invoke-StudyMeterWizard $Installer -Blocked
        if (Test-Path -LiteralPath $exe) { throw 'Setup ignored the running app.' }
    } finally { $running.Dispose() }

    Invoke-StudyMeterWizard $Installer
    Assert-StudyMeterInstall
    if ($login.GetValueNames() -contains $loginName) { throw 'Setup enabled startup without consent.' }
    if (Test-Path -LiteralPath $desktop) { throw 'The desktop shortcut should be opt-in.' }
    Write-Host 'PASS fresh per-user install with existing profile and verified Start shortcut'

    # Simulate the app's opt-in setting. Upgrade and blocked uninstall must keep it.
    $login.SetValue($loginName,$owned,[Microsoft.Win32.RegistryValueKind]::String)
    $testEntry = $true
    Copy-Item -LiteralPath (Join-Path $prior 'StudyMeter.exe') -Destination $exe -Force
    if ((Get-FileHash -LiteralPath $exe).Hash -eq $expected) { throw 'Earlier app fixture missing.' }
    Invoke-StudyMeterWizard $Installer -Options @('/TASKS=desktopicon')
    Assert-StudyMeterInstall
    Assert-ShortcutTarget $desktop
    if ($login.GetValue($loginName) -cne $owned) { throw 'Upgrade changed login preference.' }
    Write-Host 'PASS upgrade from prior apphost, optional desktop shortcut and exact payload'

    $running = [Threading.Mutex]::new($false,'Local\StudyMeter.Windows.2')
    try {
        Invoke-StudyMeterWizard $remove -Blocked
        Assert-StudyMeterInstall
        if ($login.GetValue($loginName) -cne $owned) { throw 'Blocked removal changed login preference.' }
    } finally { $running.Dispose() }
    Write-Host 'PASS running-app guard for both setup and uninstall'

    $newer = Join-Path $fixture 'newer'
    dotnet publish $project -c Release -r "win-$Arch" --self-contained false --artifacts-path "$fixture\newbuild" -o $newer '-p:FileVersion=99.0.0.0' '-p:AssemblyVersion=99.0.0.0'
    if ($LASTEXITCODE -ne 0) { throw 'Could not build newer application fixture.' }
    Copy-Item -LiteralPath (Join-Path $newer 'StudyMeter.exe') -Destination $exe -Force
    $futureHash = (Get-FileHash -LiteralPath $exe).Hash
    Invoke-StudyMeterWizard $Installer -Blocked
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $futureHash) { throw 'Setup downgraded a newer program.' }
    Copy-Item -LiteralPath $AppPath -Destination $exe -Force
    Write-Host 'PASS refuses downgrade'

    Invoke-StudyMeterWizard $remove
    Assert-StudyMeterRemoved
    if ($login.GetValueNames() -contains $loginName) { throw 'Owned login entry survived uninstall.' }
    Write-Host 'PASS uninstall removes app, shortcuts, Settings and owned login entry but retains history'

    # A second install/uninstall must not claim a different executable's command.
    $login.SetValue($loginName,$portable,[Microsoft.Win32.RegistryValueKind]::String)
    Invoke-StudyMeterWizard $Installer
    Assert-StudyMeterInstall
    if ($login.GetValue($loginName) -cne $portable) { throw 'Setup claimed a portable login entry.' }
    Invoke-StudyMeterWizard $remove
    Assert-StudyMeterRemoved
    if ($login.GetValue($loginName) -cne $portable) { throw 'Removal changed a portable login entry.' }
    Write-Host 'PASS reinstall and uninstall preserve an unrelated login command'
} finally {
    try {
        if ($testEntry -and $login.GetValue($loginName) -cin @($owned,$portable)) {
            $login.DeleteValue($loginName,$false)
        }
    } finally { $login.Dispose() }
    Remove-Item -LiteralPath $fixture -Recurse -Force
    # Only our test file is removed. Non-empty folders are never deleted.
    Remove-Item -LiteralPath $sample -Force
    foreach ($path in $history,(Split-Path $history),$data) {
        if (!(Get-ChildItem -LiteralPath $path -Force)) { [IO.Directory]::Delete($path) }
    }
}
