# Publishes FCube TV with its own .NET runtime and packs it into installer\Output\FCubeTV-Setup-<version>.exe.
# The app is compiled ahead of time (ReadyToRun) so that it starts faster.
# Needs the .NET 10 SDK or newer and Inno Setup 6 (winget install JRSoftware.InnoSetup).
param([string]$Version = '1.1.0')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $PSScriptRoot 'publish'
$schedule = Join-Path $PSScriptRoot 'publish-schedule'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup' }

foreach ($folder in $publish, $schedule) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }

dotnet publish (Join-Path $root 'FCubeTV.csproj') -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# The optional Schedule module, which the installer adds only when it is chosen.
dotnet publish (Join-Path $root 'Modules\Schedule\FCubeTV.Schedule.csproj') -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -p:Version=$Version -o $schedule
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish of the Schedule module failed.' }

& $iscc "/DAppVersion=$Version" (Join-Path $PSScriptRoot 'FCubeTV.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
