# PingPilot 2.0

PingPilot is a network diagnostics tool in two versions: a native Windows app and an Android app.
It measures the connection, finds the real bottleneck and, on Windows only, changes only the
settings that the measurements justify. Every Windows change is journaled and can be rolled back.

It is not a VPN, not a subscription, not a game overlay and not a fake booster. It has no account,
no telemetry and no cloud dependency.

## Download

| Version | Platform | File |
|---|---|---|
| Windows | Windows 10 (build 19041 or later) and Windows 11, x64, no .NET runtime needed | [PingPilot.exe (v2.0.0-win)](https://github.com/azan8033/PingPilot/releases/download/v2.0.0-win/PingPilot.exe) |
| Android | Android 7.0 (API 24) and later | [PingPilot-mobile.apk (v2.0.0-mobile)](https://github.com/azan8033/PingPilot/releases/download/v2.0.0-mobile/PingPilot-mobile.apk) |

Neither file is signed with a store or publisher certificate, so Windows SmartScreen and Android may
show a warning when you run or install it.

## Status

| Item | Status |
|---|---|
| Domain, networking, diagnostics, DNS, Wi-Fi, optimization, gaming, security, storage and infrastructure projects | Build with .NET 10 SDK, verified on Linux and on Windows |
| Automated tests | 159 tests, all pass on Linux and on a Windows runner |
| Riot API module (official API, your own key) | Compiled and unit tested: 18 tests cover the parser, the region hosts, key checks and the HTTP status wording |
| WPF desktop project (`src/PingPilot.App`) | Compiles: GitHub Actions builds it on `windows-latest` |
| `PingPilot.exe` | Built by GitHub Actions, published as release `v2.0.0-win` |
| Android project (`src/PingPilot.Mobile`, .NET MAUI) | Built by GitHub Actions on `ubuntu-latest` (APK) |
| `PingPilot-mobile.apk` | Built and published by GitHub Actions as release `v2.0.0-mobile` |
| Running the Android app on a phone | Not done: no phone was used in this project, so the screens, the Keystore and the mobile network calls are untested on a device |
| Starting the app and using it on real hardware | Not done: no build step starts the app, so adapters, Wi-Fi, DNS changes and rollback are untested on a live PC |
| Live call to Riot's API | Not done: no key was used in this project, so the first live load is untested. A rejected key, a rate limit or a timeout is shown as a plain message with the reason |
| Installer (`PingPilot-Setup.exe`) | Not built: Inno Setup is not installed in the build job |

## PingPilot Mobile

The Android version measures the real connection of the phone with TCP connects and timed DNS
lookups. It shows every network interface the device reports. It also shows the live VALORANT patch,
act and platform status from Riot's official API, with your own free key. The key stays in the Android
Keystore.

Android does not let a normal app change DNS servers, send ICMP ping packets or read Wi-Fi signal
strength without extra permissions. The mobile app does none of these things and says so on the
screen. See [MOBILE.md](docs/MOBILE.md) for the full list.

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

- Windows 10 (build 19041 or later) or Windows 11, x64, or Android 7.0 (API 24) and later.
- .NET 10 SDK to build the Windows app. No .NET runtime is needed to run the published single file.
- .NET 10 SDK and the `maui-android` workload to build the APK.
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
- [MOBILE.md](docs/MOBILE.md)
- [KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md)
