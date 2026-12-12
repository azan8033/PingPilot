# Architecture

## Goals

1. Keep UI code away from networking and optimization code.
2. Make every measurement reproducible and every change reversible.
3. Run on a 4th generation i5 with 12 GB RAM and a GT 720 without GPU work.

## Projects and dependencies

```
PingPilot.App  (WPF, net10.0-windows)
  -> PingPilot.Infrastructure
  -> PingPilot.Core

PingPilot.Infrastructure  (composition root, process runner, logging)
  -> Networking, Diagnostics, Dns, Wifi, Optimization, Gaming, Security, Storage, Core

PingPilot.Diagnostics  -> Core
PingPilot.Networking   -> Core
PingPilot.Dns          -> Core
PingPilot.Wifi         -> Core
PingPilot.Optimization -> Core, Networking, Dns
PingPilot.Gaming       -> Core
PingPilot.Security     -> Core
PingPilot.Storage      -> Core, Security
PingPilot.Core         (models, contracts, pure algorithms; no Windows API)
```

`PingPilot.Core` contains no `System.Windows`, no P/Invoke and no networking implementation. It owns
the models, the interfaces and the pure algorithms that the tests exercise:

- `LatencyStatistics.Compute` (average, median, P95, jitter, loss, outages)
- `BufferbloatGrader.Grade` and `IdentifyCulprit`
- `ConnectionStability.Score`
- `AdapterSelector.SelectActive`

## Interfaces

Everything that touches the machine sits behind a contract in `PingPilot.Core.Contracts`:
`INetworkInfoProvider`, `IWifiProvider`, `ILatencyProbeFactory`, `ILatencyMonitor`,
`IBufferbloatTester`, `IBandwidthTester`, `INetworkDiagnosticsService`, `IDnsBenchmarkService`,
`IDnsConfigurator`, `IAdapterSettingsService`, `ICommandRunner`, `IChangeJournal`,
`IHistoryRepository`, `ISettingsStore`, `IGamingSessionService`, `ISmartOptimizeService`,
`IRecommendationEngine`, `IClock`.

The WPF view models receive only these interfaces from the Microsoft DI container. No view model
starts a socket, reads the registry or runs `netsh` directly.

## Data flow: Smart Optimize

```
SmartOptimizeService.RunAsync(request)
 1 Scan       INetworkInfoProvider  (inventory, adapters, capture)
              IWifiProvider          (snapshot + scan)
              IAdapterSettingsService (driver and power state)
 2 Baseline   INetworkDiagnosticsService (gateway, external, DNS, bufferbloat)
 3 DNS        IDnsBenchmarkService
 4 Analyze    IRecommendationEngine.Analyze(BottleneckInput)
 5 Recommend  IRecommendationEngine.Recommend(input, findings)
 6 Apply      IChangeApplier -> IAdapterSettingsService | IDnsConfigurator
              IChangeJournal
 7 Verify     INetworkDiagnosticsService with the same method and target
 8 Report     SmartOptimizeReport + IHistoryRepository
```

`BottleneckInput` is a plain record. If a value is not in it, the analyzer cannot use it. This is how
the "no invented evidence" rule is enforced in code.

## Threading

- Network work is asynchronous (`async`/`await`, `CancellationToken` everywhere).
- The monitor runs one loop on a background task and publishes immutable snapshots.
- View models marshal monitor events to the UI thread with `Dispatcher.BeginInvoke`.
- No UI thread blocking on network calls; no `.Result` or `.Wait()` in the pipeline.

## Resource behaviour

- One probe per interval (default 2 s, minimum 500 ms). No probe ever runs in parallel with itself.
- The monitor keeps a bounded window (default 120 samples) instead of unbounded growth.
- Charts are custom `FrameworkElement` classes that draw with `DrawingContext`. No chart package and
  no GPU requirement. A redraw is a few hundred lines at most.
- SQLite uses WAL and one connection per operation; writes are batched per sample batch.
- Settings writes are atomic (temporary file plus replace).
- Bufferbloat and speed tests have hard caps; cancellation stops the HTTP stream immediately.
- No Windows service, no driver, no scheduled task, no background process after exit.

## Error handling

- A failed step never aborts a diagnostic pass. `NetworkDiagnosticsService` records a note and
  continues (`SafeAsync`), so the report always shows which parts succeeded.
- User cancels propagate as `OperationCanceledException` and stop the loop.
- UI commands catch exceptions and show the message in a status line; the app does not crash.
- Unhandled UI exceptions are logged and shown once, then the app continues.

## Persistence

`%LOCALAPPDATA%\PingPilot\`

- `pingpilot.db` – measurements, optimization runs, DNS reports, diagnostics, change journal.
- `settings.json` – settings, DPAPI protected when available.
- `logs\pingpilot-YYYYMMDD.log` – structured text log.
- `exports\` – reserved for redacted exports.
- `backups\` – reserved for named configuration backups.

## Testing seams

All external effects are behind interfaces, so the tests can drive:

- deterministic latency and load behaviour (`FakeProbeFactory`, `FakeLoadTester`),
- adapter and Wi-Fi state (`FakeNetworkInfoProvider`, `FakeWifiProvider`),
- change application and rollback (`FakeChangeApplier`),
- a real SQLite database in a temporary folder.
