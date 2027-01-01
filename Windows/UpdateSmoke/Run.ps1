# Run on Windows x64 or ARM64 with the .NET 10 SDK. Uses only throwaway executables.
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Run this smoke test in PowerShell on Windows.' }
$id = [Guid]::NewGuid().ToString('N')
$parent = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$root = Join-Path $parent "StudyMeter-smoke-$id"
$project = Join-Path $PSScriptRoot 'UpdateSmoke.csproj'
$rid = "win-" + ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant())
$null = New-Item -ItemType Directory -Path $root

try {
    foreach ($suffix in @(1, 2, 3, 4)) {
        $output = Join-Path $root "v$suffix"
        $artifacts = Join-Path $root "build$suffix"
        $version = if ($suffix -eq 1) { '2.2.0.6' } elseif ($suffix -eq 2) { '2.2.1.0' } elseif ($suffix -eq 3) { '2.2.3.0' } else { '2.2.4.0' }
        dotnet publish $project --configuration Release -r $rid --self-contained true --artifacts-path $artifacts --output $output "-p:FileVersion=$version" "-p:AssemblyVersion=$version" "-p:Version=$version"
        if ($LASTEXITCODE -ne 0) { throw 'Could not build test applications.' }
    }

    foreach ($mode in @('tamper', 'success', 'bridge', 'rollback', 'stable')) {
        $folder = Join-Path $root $mode
        $null = New-Item -ItemType Directory -Path $folder
        $target = Join-Path $folder 'StudyMeter.exe'
        $before = if ($mode -eq 'bridge') { 'v1/StudyMeter.exe' } elseif ($mode -eq 'stable') { 'v3/StudyMeter.exe' } else { 'v2/StudyMeter.exe' }
        $after = if ($mode -eq 'bridge') { 'v2/StudyMeter.exe' } else { 'v4/StudyMeter.exe' }
        Copy-Item -LiteralPath (Join-Path $root $before) -Destination $target
        Copy-Item -LiteralPath (Join-Path $root $after) -Destination (Join-Path $folder 'candidate.exe')
        $info = [Diagnostics.ProcessStartInfo]::new($target)
        $info.UseShellExecute = $false
        $info.WorkingDirectory = $folder
        $info.ArgumentList.Add('--test')
        $info.Environment['SM_SMOKE_ID'] = $id
        $info.Environment['SM_SMOKE_MODE'] = $mode
        $p = [Diagnostics.Process]::Start($info)
        if (-not $p.WaitForExit(70000) -or $p.ExitCode -ne 0) { throw "Update smoke failed in $mode (exit $($p.ExitCode))." }
        $p.Dispose()
        $result = Join-Path $folder 'result.txt'
        $timer = [Diagnostics.Stopwatch]::StartNew()
        while (-not (Test-Path -LiteralPath $result) -and $timer.Elapsed.TotalSeconds -lt 60) {
            Start-Sleep -Milliseconds 200
        }
        Start-Sleep -Milliseconds 500
        $expected = if ($mode -in 'success','stable') { '2.2.4.0' } else { '2.2.1.0' }
        if (-not (Test-Path -LiteralPath $result) -or [IO.File]::ReadAllText($result) -ne $expected) {
            $started = Test-Path -LiteralPath (Join-Path $folder 'failed-start.txt')
            $files = (Get-ChildItem -LiteralPath $folder -File -Recurse -Force).Name -join ', '
            throw "Expected a running $expected in $mode. Failure marker: $started. Fixture files: $files"
        }
        $reference = if ($mode -in 'success','bridge','stable') { $after } else { $before }
        if ((Get-FileHash $target).Hash -ne (Get-FileHash (Join-Path $root $reference)).Hash) {
            throw "Unexpected executable after $mode."
        }
        if (($mode -eq 'rollback') -ne (Test-Path -LiteralPath (Join-Path $folder 'failed-start.txt'))) {
            throw "The deliberate failure was not isolated to rollback."
        }
        if (Get-ChildItem -LiteralPath $folder -Directory -Force -Filter '.StudyMeter-update-*') {
            throw "A staging directory remained after $mode."
        }
        Write-Host "PASS $mode (executable $expected)"
    }
}
finally {
    if (Test-Path -LiteralPath $root) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
