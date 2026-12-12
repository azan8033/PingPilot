# PingPilot Mobile (Android)

PingPilot comes in two versions from one source:

| Version | Platform | Project | File |
|---|---|---|---|
| PingPilot for Windows | Windows 10 (19041+) and Windows 11, x64 | `src/PingPilot.App` (WPF) | `PingPilot.exe` |
| PingPilot Mobile | Android 7.0 (API 24) and later | `src/PingPilot.Mobile` (.NET MAUI) | `PingPilot-mobile.apk` |

Both versions share the same platform neutral projects: `PingPilot.Core` (models and algorithms),
`PingPilot.Riot` (Riot's official API) and `PingPilot.MobileCore` (phone measurements and settings).

## What the mobile version does

The phone does not allow what Windows allows. The app shows only what it can really measure.

1. **Connection** — the network state, the connection profiles, and every interface the device
   reports (name, type, state, link speed, addresses). A DNS lookup shows how long the resolver of the
   phone needs for two names.
2. **Measure** — real TCP connection time to four hosts: Cloudflare 1.1.1.1, Google 8.8.8.8,
   Quad9 9.9.9.9 and Riot's developer API host. It shows average, minimum, maximum, jitter, loss and
   every single sample. A failed sample is shown as a failure, not as a fast result.
3. **Riot** — the live patch, the active act, the agent and map count, and the incidents Riot reports
   for the chosen region, with your own free key from `developer.riotgames.com`. This is the same
   public API that tracker sites use: `VAL-CONTENT v1` and `VAL-STATUS v1`. No account data is
   requested.

## What the mobile version does not do

- It does not change DNS servers or adapter settings. Android blocks that for a normal app without
  root, so the app does not pretend to offer it.
- It does not send ICMP ping packets. Android does not give that right to a normal app, so the app
  measures a TCP connect instead. The number includes the radio of the phone and is higher than a
  ping on a PC.
- It does not read the Wi-Fi signal strength. That needs the location permission on Android 6 and
  later. PingPilot asks for no location, storage, camera or account permission.
- It does not read the VALORANT log file or the game servers, because the game does not run there.
- It does not test other DNS servers. The app can only time the resolver the phone already uses.

## Install the APK

1. Download `PingPilot-mobile.apk` from the `v2.0.0-mobile` release.
2. On the phone, allow the install from this source when Android asks. The file is signed with the
   Android debug key of the build machine, not with a store key.
3. Open PingPilot. The app needs no sign-in and no account.

The APK is for direct install. It is not in Google Play.

## Riot API key

1. Open `https://developer.riotgames.com/` and copy your development key.
2. In the app: **Riot** tab, paste the key, tap **Save key**.
3. Tap **Load Riot data**.

The key stays on the phone in the Android Keystore through `SecureStorage`. It is not written to the
settings file and is not sent anywhere except Riot's own host. A development key expires after 24
hours; make a new one when Riot answers `401`.

## Build

The Android project is `src/PingPilot.Mobile`. It is not part of `PingPilot.slnx`, so the Windows
build does not try to compile Android.

```bash
dotnet workload install maui-android
dotnet build src/PingPilot.Mobile/PingPilot.Mobile.csproj -c Debug -f net10.0-android
```

The APK lands in `src/PingPilot.Mobile/bin/Debug/net10.0-android/`. You need the Android SDK and a
JDK 17. GitHub Actions builds the APK on `ubuntu-latest` with
`.github/workflows/mobile-build.yml`.

The platform neutral part has tests that run on any operating system:

```bash
dotnet test tests/PingPilot.UnitTests/PingPilot.UnitTests.csproj
```

`MobileCoreTests.cs` covers the TCP timing (a real loopback connection, a refused port and a
timeout), the sample clamp, the target list, the interface reader and the settings store, including
the check that the Riot key never appears in the settings file.

## Limits of the delivery

- The APK was built by GitHub Actions. No phone was used in this project, so the screens, the
  Android Keystore path and the network calls are untested on a real device.
- The app shows its limits in the interface. Do not read a mobile TCP number as a game ping.
