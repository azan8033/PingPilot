# Testing

## How to run

```powershell
dotnet test tests/PingPilot.UnitTests/PingPilot.UnitTests.csproj
dotnet test tests/PingPilot.IntegrationTests/PingPilot.IntegrationTests.csproj
dotnet test tests/PingPilot.SecurityTests/PingPilot.SecurityTests.csproj
```

Or all at once:

```powershell
dotnet test PingPilot.slnx
```

This requires Windows because the test projects target `net10.0-windows` and the solution includes the
WPF project. On Linux, run the three test projects individually.

## Result of the last run in this environment

Linux, .NET SDK 10.0.405:

```
PingPilot.UnitTests       61 passed, 0 failed
PingPilot.IntegrationTests 9 passed, 0 failed
PingPilot.SecurityTests   37 passed, 0 failed
```

The WPF project was not compiled, so no UI test result exists.

## Coverage by area

### Unit tests (61)

- Latency statistics: average, median, P95, jitter, loss, outages, empty and all-failed input.
- Bufferbloat grading: A/B/C/D/F thresholds, loss override, culprit detection.
- Stability score bounds and verdicts.
- Bufferbloat tester: stable link gives A, loaded spike gives D/F and blames download, unreachable
  probe gives Unknown, cancellation stops the test.
- Latency monitor: bounded window, real samples, stop is safe.
- DNS wire format: header byte order, label encoding, invalid names, response parsing, NXDOMAIN.
- DNS benchmark: ranking, reliability penalty, timeout notes, resolver catalogue.
- Wi-Fi analysis: strong connection, missing adapter, disconnected, weak signal, congestion,
  5 GHz advice only when it is measurably stronger, power saving and old driver.
- Command policy: allowed reads, allowed DNS writes, rejected executable, rejected invalid IP,
  rejected missing address, rejected shell characters, rejected unknown verb.
- Bottleneck analyzer: no-bottleneck case, power management change, external loss, bufferbloat advice,
  DNS change with a real gain.
- Smart Optimize: no change needed, power change applied and verified, missing admin rights, rollback,
  no adapter.
- Gaming session: spike detection, summary, safety boundaries.

### Integration tests (9)

- SQLite: sample insert and aggregation into five minute buckets, optimization run round trip,
  diagnostics and DNS report storage, prune.
- Change journal: record, update, query by run, latest entries.
- Settings store: round trip, corrupt file fallback, clamping, missing file defaults.

### Security tests (37)

- Host, IP, port, interval, DNS list, adapter name and file name validation.
- MAC, IPv4 private/public and IPv6 redaction, computer name removal, private range detection.
- Privacy statement content, DPAPI guard on non-Windows, elevation guard.
- Anti-cheat boundary: the gaming assembly exposes no process manipulation API and references no
  native module; prohibited operations are documented.

## Simulated conditions

`tests/PingPilot.UnitTests/Fakes.cs` provides deterministic doubles:

- `FakeProbeFactory` – scripted RTT or failure per probe, counts probes.
- `FakeLoadTester` – load flags that the scripted RTT can react to, real duration.
- `FakeNetworkInfoProvider`, `FakeWifiProvider`, `FakeAdapterSettings` – invented but explicit data.
- `FakeDiagnostics`, `FakeDnsBenchmark` – fixed reports.
- `FakeChangeApplier`, `InMemoryJournal` – verify apply and rollback without touching Windows.
- `FakeMonitor` – publish snapshots for gaming tests.

These fakes never claim a real environment. They exist to prove the logic, not the integration.

## Not covered by automated tests

- WPF rendering, binding and navigation.
- Native Wifi, IP Helper and registry calls on real hardware (they are behind interfaces and would need
  a Windows runner).
- The published single file and the installer.
- Real DNS servers and real HTTP endpoints (tests never touch the network).
- Real rollback against `netsh` and the registry.

Manual checklist for those points is in [BUILD.md](BUILD.md).

## Safety of the test suite

No test writes to Windows settings, calls `netsh`, changes DNS, installs anything or contacts the
internet. The registry writer and process runner are covered by unit tests of their policy only.
