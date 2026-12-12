# Known limitations

## Delivery limitations (this build)

1. **No Windows binary was produced.** The development environment is Linux without Windows SDK or
   WPF toolchain. `PingPilot.exe` and `PingPilot-Setup.exe` must be built with
   `build/publish.ps1` on Windows.
2. **The WPF project was not compiled.** Views, bindings and the DI wiring in `App.xaml.cs` are
   written but unverified. Expect to fix small compiler or binding issues on the first Windows build.
3. **Nothing was executed on Windows.** Adapter detection, Native Wifi calls, netsh changes, the
   SQLite file on Windows and the installer are all unverified on real hardware.

## Measurement limitations

4. **No real game latency.** PingPilot measures public paths. VALORANT server latency is not readable
   locally, and the UI says so wherever a number appears.
5. **ICMP can be blocked.** A failed probe is reported as loss, not as zero latency. Switch method to
   TCP or choose another target.
6. **TCP measures handshakes.** CDN edges answer for origins, so the path can differ from the game path.
7. **Windows DNS cache affects `Dns` probes.** The dedicated DNS benchmark bypasses the cache; the live
   probe does not.
8. **Jitter is not RFC 3550.** It is the mean absolute difference of consecutive successful RTTs.
9. **P95 uses nearest rank** and needs at least 20 samples to be meaningful.
10. **Bufferbloat endpoints are third-party.** The default capped transfers use
    `speed.cloudflare.com`. If the endpoint is unreachable, the affected direction is reported as
    limited instead of guessed.
11. **USB speed and port generation** cannot be read reliably. The USB flag is a description heuristic.
12. **Channel width** is only available when the driver reports HT/VHT information elements.
13. **Wi-Fi scan results come from the Windows cache** unless a scan is requested. PingPilot never
    captures wireless frames.
14. **No IPv6 routes.** The route table reader is IPv4 only.
15. **Visibility is limited to the local host and the probe target.** Router queue state, ISP routing
    and congestion beyond the probe are invisible.

## Optimization limitations

16. **Only two changes are automatic**: adapter power management and DNS servers. Both need
    administrator rights.
17. **Router and ISP problems are not fixable from Windows.** SQM, channel changes and routing are
    router or ISP work. PingPilot reports them and offers no fake fix.
18. **No TCP, MTU, RSS, interrupt or registry tuning.** These are deliberately excluded because the
    evidence available locally does not justify the risk.
19. **`PnPCapabilities` is a registry value, not a documented public API.** It is widely used by
    drivers, is read back after writing, and is fully restored on rollback. Some drivers ignore it.
20. **DNS changes can be overridden** by DHCP renewal on some systems. The app reports what it read
    back, and a later re-check may show the DHCP value again.
21. **Rollback is verified, not guaranteed.** If a driver or Windows changes the value back, the
    read-back check fails and the rollback is reported as failed.

## Platform limitations

22. **Windows 10/11 x64 only.** No ARM64 build, no Windows 7 or 8.1.
23. **WLAN AutoConfig is required** for Wi-Fi pages.
24. **Third-party security software** can block ICMP or the process runner. The affected step fails
    with a note.
25. **Windows Server** may report no WLAN interface.
26. **Multi-homed systems** show the adapter that Windows prefers (wireless first, then the one with a
    gateway). Other adapters are listed but not measured.

## Anti-cheat

27. PingPilot never touches VALORANT, Vanguard, its process, memory or files. It also cannot guarantee
    that an anti-cheat update will never flag a new tool. No evasion is attempted.
