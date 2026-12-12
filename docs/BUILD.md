# Build and delivery

## Requirements

- Windows 10 (19041+) or Windows 11, x64.
- .NET SDK 10.0 (the project targets `net10.0-windows`).
- Inno Setup 6 for `PingPilot-Setup.exe` (optional).
- PowerShell 5.1 or later.

## One step

```powershell
.\build\publish.ps1
```

This runs the three test projects, publishes the WPF app as a self-contained single file, copies the
portable executable to `dist\PingPilot.exe` and, when Inno Setup is installed, builds
`dist\PingPilot-Setup.exe`.

Options: `-SkipTests`, `-SkipInstaller`.

## Manual steps

```powershell
dotnet restore PingPilot.slnx
dotnet test tests/PingPilot.UnitTests/PingPilot.UnitTests.csproj -c Release
dotnet publish src/PingPilot.App/PingPilot.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o publish
```

Publish settings live in `src/PingPilot.App/PingPilot.App.csproj`:

- `RuntimeIdentifier=win-x64`
- `SelfContained=true`
- `PublishSingleFile=true`
- `IncludeNativeLibrariesForSelfExtract=true` (SQLite native library is extracted at startup)
- `EnableCompressionInSingleFile=true`
- `DebugType=embedded`

## Installer

```powershell
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\PingPilot.iss
```

Output: `dist\PingPilot-Setup.exe`. The installer:

- installs `publish\*` into `%ProgramFiles%\PingPilot` (all users) or `%LocalAppData%\Programs\PingPilot`
  (per user, when the low-privilege mode is chosen),
- creates Start menu entries, an optional desktop shortcut and an uninstaller,
- removes application files on uninstall and keeps `%LOCALAPPDATA%\PingPilot` (history and settings).

## Build this environment cannot do

This delivery was produced on Linux. WPF cannot be compiled without Windows, so:

- `PingPilot.exe` and `PingPilot-Setup.exe` are **not** in the repository,
- `src/PingPilot.App` was not compiled,
- nothing was launched on Windows.

On Linux only, the platform independent part can be verified:

```bash
dotnet build src/PingPilot.Core/PingPilot.Core.csproj
dotnet test tests/PingPilot.UnitTests/PingPilot.UnitTests.csproj
dotnet test tests/PingPilot.IntegrationTests/PingPilot.IntegrationTests.csproj
dotnet test tests/PingPilot.SecurityTests/PingPilot.SecurityTests.csproj
```

## Release checklist (to run on Windows)

1. `.\build\publish.ps1` finishes without errors.
2. `publish\PingPilot.exe` exists and starts.
3. Dashboard shows the real adapter, band and link speed.
4. Network Diagnostics completes and reports a real measurement.
5. Smart Optimize completes; with no problem it reports "no measurable bottleneck".
6. Run as administrator: a DNS change applies, is verified, and rolls back.
7. Settings survive a restart.
8. Install, then uninstall, then confirm the app folder is gone and `%LOCALAPPDATA%\PingPilot` remains.
9. Check the version information on the executable.

Do not publish a build that fails any step. None of these steps were executed for this delivery.
