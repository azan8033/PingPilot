# Known limitations

## Delivery limitations (this build)

1. **The binaries come from GitHub Actions, not from a test machine.** `PingPilot.exe` is built on
   `windows-latest` and `PingPilot-mobile.apk` is built on `ubuntu-latest`. `PingPilot-Setup.exe` is
   still not built.
2. **Nothing was executed on Windows.** Adapter detection, Native Wifi calls, netsh changes, the
   SQLite file on Windows and the installer are unverified on real hardware. The app was never
   started.
3. **Nothing was executed on Android.** No phone was used. The screens, the Android Keystore path
   and the mobile network calls are untested on a device.

## Mobile limitations

1. **No ICMP.** Android does not give a normal app the right to send ICMP echo requests, so the app
   measures a TCP connect. That number includes the phone radio and is higher than a PC ping.
2. **No DNS or adapter change.** Android blocks it for a normal app, so the mobile app shows
   measurements only.
3. **No Wi-Fi signal value.** It needs the location permission, which the app does not ask for.
4. **No custom DNS test.** The app can time only the resolver the phone uses.
5. **No VALORANT log or game server ping.** The game does not run on the phone.
6. **The APK is debug signed.** A later build with another key needs an uninstall before install.
7. **The Riot key lives in the Android Keystore.** A restored backup can make the entry unreadable;
   the app then shows no key and asks for it again.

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
