# Networking

## Measurement methods

Every number in PingPilot names its method. The method is part of the sample, the report and the UI.

| Method | Implementation | What it proves | Known limits |
|---|---|---|---|
| ICMP | `System.Net.NetworkInformation.Ping` | Round trip to a host that answers ICMP | Some hosts and networks drop ICMP; a blocked reply is reported as a failed sample, not as zero latency |
| TCP | `Socket.ConnectAsync` to host:port, stopwatch | Round trip to complete a TCP handshake | Measures connection setup, not payload delivery; a CDN edge can answer instead of the origin |
| DNS | `Dns.GetHostAddressesAsync` | Name resolution through the Windows resolver and cache | Cached answers show near zero and do not represent resolver performance |
| HTTP | `HttpClient` GET with `ResponseHeadersRead` | Round trip to a public HTTP endpoint | Includes TLS and the endpoint's own time; not a game path |

Raw DNS benchmarking does not use the Windows resolver. `PingPilot.Dns` builds DNS query packets and
sends them directly over UDP to the resolver, so the result is the resolver's own latency.

## Latency and loss statistics

For a window of samples:

- **Sent / received**: sample count.
- **Loss**: `(sent - received) * 100 / sent`.
- **Average, minimum, maximum**: arithmetic over successful samples.
- **Median and P95**: nearest-rank percentile over sorted successful samples.
- **Jitter**: mean absolute difference of consecutive successful RTTs (not the RFC 3550 estimator).
- **Outages**: number of failure streaks of two or more consecutive failed probes.

A single failed probe is not an outage. A high P95 with a low median is the typical sign of
bufferbloat or Wi-Fi retries.

## Windows data collection

- **Adapters and addresses**: `NetworkInterface.GetAllNetworkInterfaces` for names, status, speed,
  MAC, addresses and DNS servers.
- **Metrics, DHCP, MTU, gateway**: `GetAdaptersAddresses` (IP Helper). Fields that Windows does not
  return stay null and are shown as unavailable.
- **Routes**: `GetIpForwardTable` (IPv4). IPv6 routes are not read.
- **Driver data**: network class registry key
  `HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}`.
- **Wi-Fi**: Native Wifi API (`wlanapi.dll`): `WlanOpenHandle`, `WlanEnumInterfaces`,
  `WlanQueryInterface` (current connection, channel number, RSSI), `WlanGetAvailableNetworkList`,
  `WlanGetNetworkBssList`, `WlanScan`. Channel width is parsed from HT Operation (IE 61) and
  VHT Operation (IE 191) when the driver reports them.
- **Elevation**: `WindowsPrincipal.IsInRole(Administrator)`.

USB adapter detection is a naming heuristic (description or registry path contains "USB"). Windows
does not expose the bus type through `NetworkInterface`, so this value can be wrong and is presented
as a hint, not as a fact.

## Bufferbloat test

Method (`BufferbloatTester`):

1. Idle: N samples to the probe target (`1.1.1.1`, ICMP) at the configured interval.
2. Download load: capped HTTP GET to `https://speed.cloudflare.com/__down?bytes=...`, with a token
   budget that keeps the rate under the configured cap. Latency is sampled during the load.
3. Upload load: capped HTTP POST to `https://speed.cloudflare.com/__up`.
4. Recovery: N samples after the load stops.

Grade (`BufferbloatGrader`), based on latency increase and loss under load:

| Grade | Increase | Loss |
|---|---|---|
| A | < 30 ms | < 1 % |
| B | < 60 ms | < 2 % |
| C | < 120 ms | < 3 % |
| D | < 250 ms | < 5 % |
| F | ≥ 250 ms | ≥ 5 % |

Culprit: an increase of 30 ms or more in a direction marks that direction. Both directions gives
`Both`.

Defaults: 20 Mbps download cap, 5 Mbps upload cap, 12 s per direction, 8 idle and 8 recovery samples.
Caps and durations are clamped in settings and can be cancelled at any time.

If the latency rise exists at the gateway, or the grade stays poor with a wired adapter, the buffer is
in the router or the ISP path. PingPilot reports that and does not offer a Windows fix.

## DNS benchmark

- Resolvers: Cloudflare, Google, Quad9, the current Windows servers (labelled as ISP) and up to four
  custom IPv4 servers.
- Domains: five common names, including `www.riotgames.com`.
- Rounds: default 3 (1 to 10). Every resolver gets every domain in every round.
- Timeout: 1000 ms per query. A secondary server is tried when the primary fails.
- Score: `median + (100 - reliability) * 2 + jitter * 0.5`, lower is better.
- Recommendation requires at least 80 % reliability and at least a third of the expected queries. A
  change is recommended only if the alternative is 15 % faster or 10 points more reliable.

DNS affects lookups. It does not change the latency of an established game connection.

## Gaming Mode

The session runs the latency monitor with a 500 ms, 1 s or 3 s interval and reports spikes, loss,
jitter and interruptions. It reads no game process, sends no packets to game servers other than the
probe target you configure, and does not modify the game.

## What PingPilot cannot see

- Actual VALORANT server latency (Riot does not expose it locally).
- Router queue state, ISP routing, and anything past the probe target.
- Wi-Fi frames, retries and airtime (that requires monitor mode and packet capture).
- IPv6 route metrics.
