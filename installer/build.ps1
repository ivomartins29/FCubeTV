# Publishes GameTime with its own .NET runtime and packs it into installer\Output\GameTime-Setup-<version>.exe.
# Needs the .NET 10 SDK or newer and Inno Setup 6 (winget install JRSoftware.InnoSetup).
param([string]$Version = '1.0.0')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $PSScriptRoot 'publish'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup' }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

dotnet publish (Join-Path $root 'GameTime.csproj') -c Release -r win-x64 --self-contained -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

& $iscc "/DAppVersion=$Version" (Join-Path $PSScriptRoot 'GameTime.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
