#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('x64','arm64')][string]$Arch,
    [Parameter(Mandatory)][string]$AppPath,
    [Parameter(Mandatory)][string]$OutputDir,
    [switch]$Smoke
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Build on Windows using PowerShell 7.' }
$Arch = $Arch.ToLowerInvariant()
$source = (Resolve-Path -LiteralPath $AppPath).ProviderPath
$metadata = [Diagnostics.FileVersionInfo]::GetVersionInfo($source)
$version = '{0}.{1}.{2}.{3}' -f $metadata.FileMajorPart,$metadata.FileMinorPart,$metadata.FileBuildPart,$metadata.FilePrivatePart
if ($metadata.ProductName -ne 'StudyMeter' -or (Get-Item -LiteralPath $source).Length -lt 12000000) {
    throw 'Use the self-contained StudyMeter single-file executable.'
}
$reader = [IO.BinaryReader]::new([IO.File]::OpenRead($source))
try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($reader.BaseStream)
    try {
        $expected = if ($Arch -eq 'x64') { 'Amd64' } else { 'Arm64' }
        if ($pe.PEHeaders.CoffHeader.Machine.ToString() -ne $expected) { throw 'Unexpected app architecture.' }
    } finally { $pe.Dispose() }
} finally { $reader.Dispose() }

$destination = (New-Item -Path $OutputDir -ItemType Directory -Force).FullName
$installer = Join-Path $destination "StudyMeter-Setup-$Arch.exe"
$scratch = [IO.Directory]::CreateTempSubdirectory('StudyMeter-build-').FullName
try {
    # Use a disposable portable compiler. Nothing is installed in Program Files.
    $inno = Join-Path $scratch 'inno'
    $setup = Join-Path $scratch 'innosetup-6.7.4.exe'
    $url = 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe'
    $digest = 'a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c'
    Invoke-WebRequest -Uri $url -OutFile $setup -MaximumRetryCount 2 -RetryIntervalSec 3
    if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash -ne $digest) {
        throw 'Inno Setup compiler SHA-256 mismatch.'
    }
    $params = @('/CURRENTUSER','/PORTABLE=1','/VERYSILENT','/NORESTART','/SUPPRESSMSGBOXES','/NOICONS','/TASKS=""',('/DIR="{0}"' -f $inno))
    $p = Start-Process -FilePath $setup -ArgumentList $params -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Inno Setup compiler extraction failed ($($p.ExitCode))." }

    # Use the original PNGs embedded in the application icon at each DPI.
    $icon = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..\StudyMeter\Assets\StudyMeter.ico'))
    for ($i = 0; $i -lt [BitConverter]::ToUInt16($icon,4); $i++) {
        $entry = 6 + $i*16
        $size = if ($icon[$entry]) { $icon[$entry] } else { 256 }
        if ($size -notin 48,64,96,128,256) { continue }
        $length = [BitConverter]::ToUInt32($icon,$entry+8)
        $start = [BitConverter]::ToUInt32($icon,$entry+12)
        [IO.File]::WriteAllBytes((Join-Path $scratch "$size.png"), $icon[$start..($start+$length-1)])
    }
    $compiler = Join-Path $inno 'ISCC.exe'
    & $compiler "/DArch=$Arch" "/DPayload=$source" "/DAppVersion=$version" "/DArt=$scratch" "/O$destination" (Join-Path $PSScriptRoot 'StudyMeter.iss')
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $installer -PathType Leaf)) {
        throw "Could not create the $Arch installer."
    }
    if ($Smoke) {
        & (Join-Path $PSScriptRoot 'Smoke.ps1') -Arch $Arch -Installer $installer -AppPath $source -Version $version
    }
    Write-Host "Installer $installer ($version)"
    Get-FileHash -LiteralPath $installer -Algorithm SHA256
} finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
