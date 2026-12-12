# VALORANT support

PingPilot shows real latency to Riot's VALORANT network without touching VALORANT or Vanguard.

## What PingPilot does

1. **Reads VALORANT's own log file.**
   Path: `%LOCALAPPDATA%\VALORANT\Saved\Logs\ShooterGame.log`.
   The file is opened read-only (`FileShare.ReadWrite | Delete`), so VALORANT keeps writing.
   Only the last 4 MiB is read.

   Values taken from the log:
   - region (`/regions/<code>` and `glz-<region>-1.<shard>.a.pvp.net`)
   - match state (`Reconcile called with the current state: InGame`)
   - match id (`MatchId: <uuid>`)
   - map (`Map Name:`)
   - agent (`Current character: Default__<name>_PC_C`)

   These are the same lines the Overwolf game events provider reads. If the log has no
   value, PingPilot shows it as unavailable. It does not guess.

2. **Pings Riot's published server addresses.**
   Riot publishes one address per region in its own tracert guide:
   <https://support-valorant.riotgames.com/hc/en-us/articles/360047225674-How-to-Use-Tracert-to-Obtain-Network-Logs>

   The list lives in `ValorantServerCatalog`. PingPilot adds no address of its own and does
   no scanning. It sends ICMP echo to the address you select and reports average, P95,
   jitter and loss from those replies.

## What PingPilot never does

- no DLL injection, no process injection
- no reading or writing game memory
- no hooks, no overlays, no kernel driver
- no packet interception or filtering
- no change to any VALORANT or Riot file
- no bypass of Vanguard and no attempt to hide from it

The log file and the ICMP echo are ordinary file and network operations that any monitoring
tool performs. That is why this path is the one anti-cheat rules allow.

## Honest limits

- The measured value is the time to **Riot's regional server address**, not to the exact
  game instance of your current match. The in-game ping counter also includes game server
  time, so the two numbers differ.
- Region comes from the log. If the log has no region line yet, choose an address yourself.
- Some networks and hosts block ICMP. PingPilot then shows "unavailable" and does not
  invent a number.
- Reading log files is not blocked by Vanguard today, but Riot can change its client at any
  time. No tool can promise that an anti-cheat will never raise a false positive.
