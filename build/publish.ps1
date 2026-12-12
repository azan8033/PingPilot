# PingPilot build script. Run on Windows 10 or later with the .NET 10 SDK.
# Optional: Inno Setup 6 (ISCC.exe) to produce PingPilot-Setup.exe.

param(
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

Write-Host "== .NET SDK =="
dotnet --version

if (-not $SkipTests) {
    Write-Host "== Tests =="
    dotnet test tests/PingPilot.UnitTests/PingPilot.UnitTests.csproj -c Release
    dotnet test tests/PingPilot.IntegrationTests/PingPilot.IntegrationTests.csproj -c Release
    dotnet test tests/PingPilot.SecurityTests/PingPilot.SecurityTests.csproj -c Release
}

Write-Host "== Publish self-contained single file =="
if (Test-Path publish) { Remove-Item publish -Recurse -Force }
dotnet publish src/PingPilot.App/PingPilot.App.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=embedded `
    -o publish

if (-not (Test-Path "publish/PingPilot.exe")) {
    throw "PingPilot.exe was not produced."
}

Write-Host "== Portable executable =="
Copy-Item "publish/PingPilot.exe" "dist/PingPilot.exe" -Force -ErrorAction SilentlyContinue

if (-not $SkipInstaller) {
    $iscc = @(
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1

    if ($iscc) {
        Write-Host "== Installer =="
        & $iscc "installer/PingPilot.iss"
        if (-not (Test-Path "dist/PingPilot-Setup.exe")) {
            throw "PingPilot-Setup.exe was not produced."
        }
    }
    else {
        Write-Warning "Inno Setup 6 was not found. Install it to build PingPilot-Setup.exe."
    }
}

Write-Host "Done. Output: publish/PingPilot.exe and dist/"
