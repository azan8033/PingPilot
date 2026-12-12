# Riot API: the engine behind tracker sites

Tracker sites and stat apps read VALORANT data from Riot's own developer API at
`developer.riotgames.com`. That is the platform the game's data comes from. There is no separate
public "game engine API" and Riot does not publish a server-side API for ping or routing.

PingPilot uses the same official API, with your own key, and asks for two things only:

| Endpoint | What it gives | Why it is useful |
|---|---|---|
| `GET /val/content/v1/contents?locale=en-US` | live patch, active act, the list of agents and maps | shows that the app reads current Riot data, not a hard-coded list |
| `GET /val/status/v1/platform-data` | Riot's own incidents and maintenance for the region | explains a bad session that is Riot's problem, not your network |

Hosts: `na`, `eu`, `ap`, `kr` on `https://{host}.api.riotgames.com`. Nothing else is called.

## Get a key

1. Open https://developer.riotgames.com/ and sign in with your Riot account.
2. Copy the development key (`RGAPI-...`).
3. In PingPilot, open **Gaming** → **Riot API**, paste the key, press **Save key**.
4. Choose the region host, then press **Load Riot data**.

A development key expires 24 hours after Riot issues it. Make a new one and paste it again. Riot
gives production keys only to approved applications; PingPilot does not need one.

## What is stored and what is sent

- The key is stored in the settings file in `%LOCALAPPDATA%\PingPilot`, protected with DPAPI for
  your Windows user. **Remove key** deletes it.
- The key goes only to Riot's API host, in the `X-Riot-Token` header of the two requests above.
- PingPilot does not ask for your Riot ID, PUUID, match history, rank or any account data. It
  cannot show your stats, and it does not pretend to.

## Why this is not a game modification

- No process is opened, no memory is read, no file of the game is changed.
- No overlay, no hook, no driver, no packet interception.
- It is a normal HTTPS request from this app to Riot's documented public API with your key.

## Limits

- Values appear only after Riot answers. Without a key, or when Riot rejects it, the panel says
  "unavailable" and gives the reason. PingPilot never fills the gap with a guess.
- The Riot API has no in-game ping number. For latency PingPilot measures the addresses Riot
  publishes in its own tracert guide, as described in [VALORANT.md](VALORANT.md).
- This module was compiled and unit tested, but it has not been run against Riot's live API from a
  Windows PC in this project. Treat the first live load as a test.
