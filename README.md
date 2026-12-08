# SuperHA

A **Home Assistant dashboard for the Supernote** Nomad (and Manta). When the tablet isn't being used to write, it becomes an e-ink wall panel for your home: temperatures, lights, doors, presence and anything else HA knows about, drawn in crisp black and white. Tap a light or switch to toggle it.

*Not made by or affiliated with Ratta / Supernote or Nabu Casa / Home Assistant.*

> **Status: early scaffold (v0.1.0).** The app builds and talks to Home Assistant, but nothing has been tried on a real Nomad yet. See [Roadmap](#roadmap).

## How it works

SuperHA is a sideloaded **Android app** written in **C# / .NET 10** (`net10.0-android`), in the spirit of [SuperBoard](https://github.com/weedwhitesandwine/SuperBoard). It is not a Supernote InkHub plugin, because official plugins only add buttons inside NOTE/DOC and can't take over the screen.

- It reads entity states from the **Home Assistant REST API** using a long-lived access token, and draws its own tiles on a Canvas. It doesn't embed the Lovelace web UI, which ghosts badly on e-ink.
- There are two ways to show it:
  - **Open the app**: the board goes full screen and keeps the tablet awake for as long as it's open, like SuperBoard. Leave the app and the tablet's own sleep settings apply again.
  - **Screensaver** (experimental): SuperHA registers an Android screensaver (`DreamService`), so the board can appear by itself when the tablet goes idle on its charger. The Supernote has no menu for this, so you switch it on once over adb. See [docs/screensaver.md](docs/screensaver.md).
- The app has no server or account of its own and does no tracking. The tablet talks straight to your HA instance over your Wi-Fi.

## Repository layout

| Path | What |
|---|---|
| `src/SuperHA.Core` | Platform-independent `net10.0` library: HA REST client, entity model, dashboard config, value formatting. |
| `src/SuperHA` | The `net10.0-android` app: `MainActivity` (full-screen board), `DashboardDreamService` (screensaver), `SettingsActivity`, `BoardView` (e-ink renderer). |
| `tests/SuperHA.Core.Tests` | xUnit tests for the core library. They run on any machine, with no Android needed. |
| `docs/` | Design notes and device guides. |

## Building

You need:

- **.NET SDK 10.0.300 or later** (pinned by `global.json`)
- the Android workload: `dotnet workload install android` (or `maui-android`)
- **JDK 17** and the **Android SDK** (platform 36)

Then, from the repo root:

```powershell
./build.ps1
```

This runs the tests and builds `artifacts/io.github.uncled1023.superha-Signed.apk`. The script finds JDK 17 and the Android SDK by itself, so an older Java on `PATH` doesn't get in the way. Other options:

- `-Install` installs the APK on the connected tablet with adb afterwards.
- `-SkipTests` skips the tests.
- `-Configuration Debug` makes a debug build.
- `-JavaHome` and `-AndroidSdk` override the auto-detection.

Release builds are signed with the default .NET Android debug key for now, which is fine for your own tablet.

## Installing on the Supernote

1. On the tablet, go to **Settings → Security & Privacy → Sideloading** and switch it on. Then connect the tablet over USB and allow USB debugging.
2. Build and install in one go with `./build.ps1 -Install`, or install an APK you've already built:
   ```bash
   adb install -r artifacts/io.github.uncled1023.superha-Signed.apk
   ```
3. Open **SuperHA**, then **long-press** anywhere for Settings. Fill in:
   - **Home Assistant URL**, e.g. `http://192.168.1.10:8123`. A `.local` name may not resolve on the tablet, so an IP is safer.
   - **Long-lived access token**: in HA, open your profile, go to **Security**, then **Long-lived access tokens**, and create one.
   - **Entities**: one entity id per line, e.g. `sensor.living_room_temperature`.
4. Tap **Test connection**, then **Save**.

To remove the app: `adb uninstall io.github.uncled1023.superha`

## Security notes

- The token is stored in the app's private storage, like SuperBoard keeps its calendar addresses. Anyone with that token can control your home, so give SuperHA its own HA user if you can, and revoke the token in HA if the tablet is lost.
- Cleartext HTTP is allowed because most HA installs on a home network use `http://`. Use HTTPS if you reach HA from outside your home.

## Roadmap

- [ ] Run on a real Nomad: check rendering, refresh and touch, and whether the screensaver starts
- [ ] Pick entities from a list fetched from HA, instead of typing ids
- [ ] Enter the URL and token from a phone with a QR code (like SuperBoard's calendar flow)
- [ ] Group tiles into areas or sections, with multiple pages and swipe
- [ ] Live updates over the HA WebSocket API instead of polling
- [ ] Icons, a clock, and weather from a `weather.*` entity
- [ ] Landscape and portrait layouts for the Nomad (1404 × 1872) and Manta (1920 × 2560)
- [ ] Proper release signing and GitHub Releases

## Licence

MIT, see [LICENSE](LICENSE).
