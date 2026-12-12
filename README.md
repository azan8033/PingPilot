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
| `PingPilot.exe` / `PingPilot-Setup.exe` | Not produced here: this environment is Linux and has no Windows SDK or WPF toolchain |
| Behaviour on real Wi-Fi hardware | Not verified here; needs a Windows 10 machine |

The development machine used for this delivery could not run WPF or produce a Windows binary.
Windows binaries must be built with `build/publish.ps1` on Windows 10 or later. See
[BUILD.md](docs/BUILD.md).

## What it does

- **Hardware and adapter detection**: Windows build, CPU, RAM, adapters, driver provider/version/date,
  USB adapter hint, link speed, gateway, DNS, DHCP server, interface metric, IPv4 and IPv6 state.
- **Wi-Fi intelligence**: current SSID, band, channel, channel width, RSSI, PHY, visible networks,
  co-channel and overlapping neighbours, power management state and driver age.
- **Network diagnostics**: gateway, external target, DNS lookup, packet loss, jitter, average, median,
  P95 and maximum latency. Each value names its method: ICMP, TCP, DNS or HTTP.
- **Bufferbloat**: idle latency, latency under a capped download, latency under a capped upload,
  recovery, loss under load, grade A–F and upload/download culprit.
- **DNS benchmark**: Cloudflare, Google, Quad9, the current Windows servers and custom servers, with
  repeated lookups, median, P95, jitter, timeout rate and a recommendation based on many samples.
- **Smart Optimize**: seven phases (scan, baseline, analyze, recommend, apply, verify, report) with a
  before/after report that never invents an improvement.
- **Gaming Mode**: session monitoring for jitter, loss, spikes and interruptions without touching the
  game or its anti-cheat.
- **History and rollback**: SQLite history, change journal, verified rollback.

## What it will not do

- Disable Windows Defender, the firewall, Windows Update, IPv6 or security services.
- Apply generic gaming registry scripts or random TCP, RSS, MTU or interrupt changes.
- Inject into processes, read game memory, install drivers or intercept packets.
- Claim that a Windows setting fixes router or ISP congestion.
- Claim that a DNS change or a public probe measurement equals VALORANT server latency.
- Send diagnostics anywhere.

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

## Run from source

```powershell
dotnet run --project src/PingPilot.App/PingPilot.App.csproj
```

## Layout

```
src/
  PingPilot.App            WPF shell, views, view models, tray icon
  PingPilot.Core           models, contracts, statistics, grading
  PingPilot.Networking     ICMP/TCP/HTTP/DNS probes, IP Helper, adapter registry
  PingPilot.Diagnostics    latency monitor, bufferbloat, bandwidth, diagnostics pass
  PingPilot.Wifi           Native Wifi API and wireless analysis
  PingPilot.Optimization   analyzer, planner, applier, journal use, Smart Optimize
  PingPilot.Dns            DNS wire format, UDP transport, benchmark
  PingPilot.Gaming         gaming session service, Vanguard safety boundaries
  PingPilot.Security       validation, redaction, DPAPI, credential store, privacy
  PingPilot.Storage        SQLite history, journal, settings
  PingPilot.Infrastructure DI composition, allowlisted process runner, file logging
tests/
  PingPilot.UnitTests      61 tests
  PingPilot.IntegrationTests 9 tests
  PingPilot.SecurityTests  37 tests
installer/                 Inno Setup script
build/                     publish script
docs/                      architecture, security, networking and limits
```

## Documentation

- [ARCHITECTURE.md](docs/ARCHITECTURE.md)
- [NETWORKING.md](docs/NETWORKING.md)
- [OPTIMIZATION_GUIDE.md](docs/OPTIMIZATION_GUIDE.md)
- [SECURITY.md](docs/SECURITY.md)
- [WINDOWS_COMPATIBILITY.md](docs/WINDOWS_COMPATIBILITY.md)
- [BUILD.md](docs/BUILD.md)
- [TESTING.md](docs/TESTING.md)
- [KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md)
