# Optimization guide

PingPilot changes two things automatically, and only when measured evidence supports them. Everything
else is guidance.

## 1. Adapter power management

**Setting**: `PnPCapabilities` (DWORD) in the adapter's class registry key.

**Meaning of the bits**:

- `0x18` (24) set = Windows may turn the device off to save power.
- `0x18` clear = Windows keeps the device powered.

**When proposed**: the adapter currently allows power saving and there is a reason to expect loss:

- weak or very weak Wi-Fi signal, or
- measurable bufferbloat (grade C or worse), or
- jitter at or above 5 ms in the baseline.

**What is written**: `current | 0x18`. Other bits are preserved.

**Risk**: low. Battery life on a laptop can drop a little. Wi-Fi stability usually improves.

**Rollback**: the exact original value is stored in the journal and written back, then read again.
Rollback is reported as successful only when the read-back matches.

**Requires**: administrator rights. Without them the change is journaled as `Skipped`.

## 2. DNS servers

**Setting**: IPv4 DNS servers of the active adapter, via `netsh interface ipv4 set dnsservers`.

**When proposed**: the benchmark has at least 80 % reliability for the alternative and the alternative
is at least 15 % faster, or at least 10 points more reliable, than the current resolver.

**What is written**: up to four validated IPv4 servers. Values are validated before the command runs;
the command policy also rejects anything that is not a valid IP.

**Risk**: low. A broken resolver breaks names, not established connections. That is why the previous
servers are captured first.

**Rollback**: previous servers are set again, or DNS is reset to DHCP when the previous state was
automatic. Read-back verification is required.

**Requires**: administrator rights.

## What is never changed

- TCP autotuning, congestion provider, RSS, interrupt moderation, offloads.
- MTU and packet size settings.
- Interface metrics and route metrics (reported only if a conflict is obvious).
- IPv6 state.
- Windows Defender, Firewall, Update, BITS or any security service.
- Random services, generic "gaming" registry scripts, third-party drivers.
- Anything that needs a kernel driver, packet filter or process injection.

These are excluded by design, not by a missing feature: the evidence available to a local application
does not justify them, and the risk is higher than the possible gain.

## Reading the Smart Optimize result

The report shows:

- baseline latency (average, jitter, loss, sample count),
- findings with the exact evidence lines,
- recommendations with change, expected benefit, risk and rollback plan,
- applied changes with verification state,
- a second measurement with the same method and target,
- a verdict that says "no measurable bottleneck" when nothing is wrong.

`MeasuredImprovement` requires the after-average to be at least 0.5 ms lower without worse loss. A
result within noise is reported as "did not clearly improve", never as a win. If the after-measurement
is at least 3 ms worse or loss is 2 points worse, the report recommends a rollback.

## Honest expectations

- A DNS change can shorten the first connection and fix broken lookups. It cannot lower in-game ping.
- Disabling adapter power saving can remove idle-related spikes. It cannot fix congestion at the router.
- Bufferbloat at the router needs SQM on the router. PingPilot says so instead of pretending otherwise.
- A stable 50 ms connection is better than an unstable link that occasionally shows 30 ms. PingPilot's
  scoring follows that rule: loss and jitter cost more than average latency.
