$ErrorActionPreference = 'Stop'
# Build in a dedicated job. Nothing from the test build is published.
$win = Split-Path $PSScriptRoot
$src = Join-Path $win 'StudyMeter'
$probe = Join-Path $PSScriptRoot 'Smoke.targets'
dotnet build $src -c Release "-p:CustomAfterMicrosoftCommonTargets=$probe" -o "$win/control-check"
if ($LASTEXITCODE -ne 0) { throw 'Could not build controls probe' }
dotnet "$win/control-check/StudyMeter.dll"
if ($LASTEXITCODE -ne 0) { throw 'Window control check failed' }
