# Builds artifacts\RaceForge-Setup-<version>.exe from a published app folder.
# Publish first (see docs\release.md), or pass -PublishDir for another folder.
param(
    [string]$PublishDir = (Join-Path $PSScriptRoot "..\artifacts\win-x64")
)
$ErrorActionPreference = "Stop"
$csproj = Join-Path $PSScriptRoot "..\src\RaceForge.Studio\RaceForge.Studio.csproj"
$version = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not (Test-Path (Join-Path $PublishDir "RaceForge.Studio.exe"))) { throw "No RaceForge.Studio.exe in $PublishDir. Publish first." }
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 is not installed: winget install JRSoftware.InnoSetup" }
& $iscc "/DAppVersion=$version" "/DPublishDir=$((Resolve-Path $PublishDir).Path)" (Join-Path $PSScriptRoot "RaceForge.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
# The README links download\RaceForge-Setup.exe on main, so the newest installer is kept there under a fixed name.
$built = Join-Path $PSScriptRoot "..\artifacts\RaceForge-Setup-$version.exe"
$download = Join-Path $PSScriptRoot "..\download"
New-Item -ItemType Directory -Force $download | Out-Null
Copy-Item $built (Join-Path $download "RaceForge-Setup.exe") -Force
# The app's Update button compares this with its own version, so raise <Version> in the csproj for each update.
Set-Content -Path (Join-Path $download "version.txt") -Value $version -Encoding ascii
"Copied to download\RaceForge-Setup.exe and wrote download\version.txt ($version). Commit and push both to publish the update."
