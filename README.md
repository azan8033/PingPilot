# PingPilot 2.0

PingPilot is a native Windows network diagnostics and optimization tool. It measures the
connection, finds the real bottleneck and changes only the Windows settings that the measurements
justify. Every change is journaled and can be rolled back.

It is not a VPN, not a subscription, not a game overlay and not a fake booster. It has no account,
no telemetry and no cloud dependency.

## Download

Windows 10 (build 19041 or later) and Windows 11, x64, no .NET runtime needed:

[PingPilot.exe (release v2.0.0-win)](https://github.com/azan8033/PingPilot/releases/download/v2.0.0-win/PingPilot.exe)

The file is not code-signed, so Windows SmartScreen may show a warning when you run it.

## Status

| Item | Status |
|---|---|
| Domain, networking, diagnostics, DNS, Wi-Fi, optimization, gaming, security, storage and infrastructure projects | Build with .NET 10 SDK, verified on Linux and on Windows |
| Automated tests | 149 tests, all pass on Linux and on a Windows runner |
| Riot API module (official API, your own key) | Compiled and unit tested: 18 tests cover the parser, the region hosts, key checks and the HTTP status wording |
| WPF desktop project (`src/PingPilot.App`) | Compiles: GitHub Actions builds it on `windows-latest` |
| `PingPilot.exe` | Built by GitHub Actions, published as release `v2.0.0-win` |
| Starting the app and using it on real hardware | Not done: no build step starts the app, so adapters, Wi-Fi, DNS changes and rollback are untested on a live PC |
| Live call to Riot's API | Not done: no key was used in this project, so the first live load is untested. A rejected key, a rate limit or a timeout is shown as a plain message with the reason |
| Installer (`PingPilot-Setup.exe`) | Not built: Inno Setup is not installed in the build job |

## VALORANT

PingPilot reads Riot's own official developer API with your free key (the API that tracker sites
use) and shows the live patch, the active act, the agent and map count, and the incidents Riot
reports for your region. It asks for content and platform status only: no Riot ID, PUUID, match
history or account data. See [RIOT_API.md](docs/RIOT_API.md) for the two endpoints and the key steps.

PingPilot also reads the log file that VALORANT writes for itself and pings the server
addresses that Riot publishes in its own tracert guide. It does not open the game, read its
memory, hook it or change any Riot file. The log scan gives the region, the match state, the map
and the agent; the ping measures real round-trip time to Riot's regional address.

Read-only by design: no injection, no overlays, no kernel driver, no packet interception. See
[VALORANT.md](docs/VALORANT.md) for the exact list of allowed and prohibited operations.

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
- [VALORANT.md](docs/VALORANT.md)
- [RIOT_API.md](docs/RIOT_API.md)
- [KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md)
