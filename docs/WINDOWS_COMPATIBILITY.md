# Windows compatibility

## Supported

- Windows 10 (19041 or later) x64.
- Windows 11 x64.
- .NET 10 target, self-contained publish, so no runtime install is required.

## Tested here

Only the non-UI projects were built and tested, on Linux with .NET SDK 10.0.405. That covers all
networking, diagnostics, DNS, Wi-Fi analysis, optimization, security and storage logic.

Not tested here: WPF compilation, the published executable, the installer, and any behaviour on real
Windows hardware. Those steps need a Windows machine.

## Windows APIs used

| Area | API | Notes |
|---|---|---|
| ICMP | `System.Net.NetworkInformation.Ping` | Allowed for standard users |
| Addresses, metrics, DHCP, MTU, gateway | `iphlpapi!GetAdaptersAddresses` | Documented, read only |
| Routes | `iphlpapi!GetIpForwardTable` | IPv4 only |
| Wi-Fi | `wlanapi!Wlan*` | Native Wifi API, read only; scan is user initiated |
| DNS change | `netsh interface ipv4 set/add dnsservers` | Administrator |
| Adapter power | Registry `PnPCapabilities` | Administrator, read back |
| Memory total | `kernel32!GlobalMemoryStatusEx` | Read only |
| Elevation | `WindowsPrincipal` | Read only |
| DPAPI | `ProtectedData` | Current user |
| Credential Manager | `advapi32!Cred*` | Present, unused by default |

## Hardware notes for the target machine

Target: i5 4th generation, 12 GB DDR3, GT 720 2 GB, USB Wi-Fi adapter, Windows 10.

- The app is a 64-bit process. A 32-bit-only USB Wi-Fi driver still works because Windows exposes the
  adapter through the OS, not through the app.
- USB 2.0 versus USB 3.0: Windows reports the negotiated speed, not the port version. PingPilot shows
  the link speed and flags USB in the adapter description as a hint. It does not guess the port type.
- USB 3.0 interference at 2.4 GHz is real but cannot be proven from API data. The guide recommends
  testing another port and an extension cable instead of claiming a measurement.
- The GT 720 is not used. All charts are drawn on the CPU.
- 12 GB RAM is far above the working set of the app (typically under 150 MB).

## Services and state

- Depends on the WLAN AutoConfig service for Wi-Fi data. If it is stopped, the Wi-Fi page reports that
  the service is unavailable instead of failing.
- No dependency on a specific adapter vendor or chipset. Driver name and version are displayed when the
  registry key is readable.
- IPv6 is read and reported, never disabled.

## Known incompatibilities

- ARM64 Windows is not built. The publish target is win-x64.
- Windows 7 and 8.1 are not supported by .NET 10.
- Windows Server editions were not considered; the Wi-Fi page may report no WLAN interface.
- A virtual adapter or VPN may appear as the active adapter. PingPilot shows what Windows reports.
- Third-party firewall or endpoint agents can block ICMP or the process runner. The affected step is
  reported as failed with a note.
