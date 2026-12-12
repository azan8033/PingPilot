# PingPilot 2.0

PingPilot is a native Windows network diagnostics and optimization tool. It measures the
connection, finds the real bottleneck and changes only the Windows settings that the measurements
justify. Every change is journaled and can be rolled back.

It is not a VPN, not a subscription, not a game overlay and not a fake booster. It has no account,
no telemetry and no cloud dependency.

## Status of this delivery

The complete source project is in this repository. Build and verification status:

| Item | Status |
|---|---|
| Domain, networking, diagnostics, DNS, Wi-Fi, optimization, gaming, security, storage and infrastructure projects | Build with .NET 10 SDK, verified |
| Automated tests | 107 tests, all pass (Linux, .NET 10.0.405) |
| WPF desktop project (`src/PingPilot.App`) | Written, not compiled in this environment |
| `PingPilot.exe` / `PingPilot-Setup.exe` | Not produced: the build machine was Linux and had no Windows SDK or WPF toolchain |
| Behaviour on real Wi-Fi hardware | Not verified; needs a Windows 10 or 11 machine |

Windows binaries must be built with `build/publish.ps1` on Windows 10 or later. See
[docs/BUILD.md](docs/BUILD.md).

## Requirements

- Windows 10 (build 19041 or later) or Windows 11, x64.
- .NET 10 SDK to build. No .NET runtime is needed to run the published single file.
- Administrator rights only for DNS and adapter power changes. Everything else runs as a standard user.
- Inno Setup 6 for the installer (optional).

## Build

```powershell
# On Windows, from the repository root:
.\build\publish.ps1
```

The script runs the tests, publishes a self-contained single file to `publish\PingPilot.exe` and,
when Inno Setup is installed, builds `dist\PingPilot-Setup.exe`.

## Documentation

- [ARCHITECTURE.md](docs/ARCHITECTURE.md)
- [NETWORKING.md](docs/NETWORKING.md)
- [OPTIMIZATION_GUIDE.md](docs/OPTIMIZATION_GUIDE.md)
- [SECURITY.md](docs/SECURITY.md)
- [WINDOWS_COMPATIBILITY.md](docs/WINDOWS_COMPATIBILITY.md)
- [BUILD.md](docs/BUILD.md)
- [TESTING.md](docs/TESTING.md)
- [KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md)
