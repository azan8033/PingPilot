# Security and privacy

## Least privilege

- The application manifest requests `asInvoker`. PingPilot starts as a standard user.
- DNS and adapter power changes check for administrator rights and fail closed with a clear message.
- No Windows service, driver, scheduled task or startup entry is installed.
- No elevation prompt is triggered silently; the user restarts the app as administrator when needed.

## Allowed operations

`CommandPolicy` is an allowlist, not a filter:

- Executables: only `netsh` and `ipconfig` from `%SystemRoot%\System32`.
- Verbs: `interface ipv4 show`, `interface ipv6 show`, `interface tcp show`, `interface wlan show`,
  `wlan show`, `interface ipv4 set dnsservers`, `interface ipv4 add dnsservers`,
  `interface ipv4 set interface`, `interface ipv6 set/add dnsservers`.
- Arguments: no newline, no `| & > < ; ` $`, maximum length, and every address argument must parse as
  an IP address. A DNS change with no valid address is rejected.
- Execution: `UseShellExecute=false`, no shell, `ArgumentList` only, timeout with process-tree kill.

Any other executable or verb (PowerShell, cmd, reg, sc, bcdedit) is refused before it runs. A unit test
covers the refusal paths.

## Registry writes

One value is written: `PnPCapabilities` on the active adapter's class key, and only with administrator
rights. The value is read back and compared before success is reported.

## Data protection

- Settings are protected with DPAPI (`CurrentUser`) when available. On a non-Windows host they are
  stored as plain JSON and the app still works.
- The SQLite database and log files contain network measurements, adapter names and driver versions.
  They stay in `%LOCALAPPDATA%\PingPilot`.
- No credential is stored. The Windows Credential Manager wrapper exists for opt-in future use and is
  not used by the app today.

## Input validation

`InputValidator` checks host names, IPv4 addresses, ports, intervals, sample counts, adapter names and
file names. Settings are clamped again on load, so a hand-edited JSON file cannot create dangerous
values: intervals between 0.5 s and 60 s, caps between 1 and 100 Mbps, up to four validated DNS
servers, at most eight probe targets.

## Redaction

`RedactionService` replaces MAC addresses, private and public IPv4 addresses, IPv6 addresses and the
computer name before text leaves the machine (manual export or copy). It is applied on demand, not
automatically to the local database, because the local database is the working record.

## Privacy

Collected locally: latency samples, aggregated history, diagnostic reports, optimization history,
adapter and driver data, Wi-Fi signal values, settings.

Never collected: Wi-Fi passwords, WLAN keys, router credentials, serial numbers, browsing history,
game account data, input content, screenshots.

Never transmitted: any of the above. There is no account, no telemetry, no analytics and no crash
upload. Network traffic is limited to the probe targets, the DNS resolvers under test and the capped
HTTP endpoints used by the bufferbloat and speed tests.

## Network exposure

- Probes are outbound only. Nothing listens on a port.
- No packet capture, no promiscuous mode, no ARP manipulation, no route injection.
- No local proxy, no traffic interception, no TLS inspection.

## Anti-cheat policy

PingPilot never interacts with VALORANT or Vanguard: no DLL or process injection, no memory read or
write, no kernel driver or hook, no input automation, no game file edits, no overlay, no anti-cheat
bypass or evasion, no hidden process. Only documented Windows networking APIs are used. Complete
compatibility with a future anti-cheat update cannot be guaranteed, and PingPilot does not claim
immunity from a false positive. If a vendor flags the tool, the remedy is a support request with the
vendor, not an evasion technique.

## Reporting

A security problem should be reported privately to the project maintainer with steps to reproduce.
No diagnostic upload is required or requested.
