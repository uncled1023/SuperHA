# SuperHA

[![Sponsor](https://img.shields.io/github/sponsors/uncled1023?label=Sponsor&logo=GitHub)](https://github.com/sponsors/uncled1023)

A **Home Assistant dashboard for the Supernote** Nomad (and Manta). When the tablet isn't being used to write, it becomes an e-ink wall panel for your home, drawn in crisp black and white from a dashboard you design in Home Assistant itself. A companion **Home Assistant add-on** shows you exactly what the tablet will display, live, while you edit.

<p align="center"><img src="docs/images/split-view.png" width="80%" alt="A Home Assistant dashboard with its e-ink version beside it, in side-by-side mode"></p>
<p align="center"><em>Side by side on HA's own dashboard page: edit on the left, see the tablet's version on the right.</em></p>

<p align="center">
  <img src="docs/images/eink-home.png" width="32%" alt="E-ink board: lights, thermostat, weather and calendar">
  <img src="docs/images/eink-energy.png" width="32%" alt="E-ink board: energy gauges, distribution, devices and gas">
  <img src="docs/images/eink-everyday.png" width="32%" alt="E-ink board: clocks, areas, alarm, lights and humidifier">
</p>
<p align="center"><em>What the Nomad shows (demo data): views as tabs, pages at the bottom, a gear for settings.</em></p>

<p align="center"><img src="docs/images/nomad-screenshot.png" width="45%" alt="Screenshot from a Supernote Nomad: light tiles, weather forecast, a thermostat and a temperature history graph"></p>
<p align="center"><em>A screenshot taken on a real Nomad (<code>adb shell screencap</code>), from a dashboard in a real Home Assistant.</em></p>

*Not made by or affiliated with Ratta / Supernote or Nabu Casa / Home Assistant.*

> **Status: v0.10.** Runs in a real HA OS install and on a Nomad: the board, taps, pages, view tabs, the live preview and the screensaver all work. See [Roadmap](#roadmap).

## How it works

```
 Home Assistant ──WebSocket──►  SuperHA add-on (HA OS)      ──►  sidebar panel: live e-ink preview
       ▲                          └ SuperHA.Render ◄─┐
       │                                             │ same code, same fonts
       └──────────WebSocket──────  SuperHA app on the Supernote ──►  the board
                                    └ SuperHA.Render ◄─┘
```

- **You design the board in Home Assistant**, with HA's normal dashboard editor and entity pickers. A dashboard just for the tablet works best.
- **One renderer, two places.** `SuperHA.Render` turns a Lovelace dashboard into black-and-white e-ink cards. The tablet app and the add-on both run this same C# code, with the same embedded font, so the preview in HA is exactly what the tablet shows.
- **Cards use HA's own config.** Each supported card type (thermostat, tile, entities…) reads the same YAML that HA uses and is redrawn for e-ink. Colour becomes words, fills and marks. Cards we don't support yet still show their entities as a plain list, so nothing goes missing.
- **Live.** Both the tablet and the add-on use HA's WebSocket API, so they see state changes and dashboard edits as they happen. The tablet batches redraws to at most one every 5 seconds, which keeps e-ink flashing down.

### Supported cards

`entities`, `glance`, `tile`, `button`, `heading`, `markdown` (plain text; templates aren't evaluated), `entity`, `sensor` (value only for now), `gauge`, `thermostat`, `calendar` (as an agenda of the next few days), `sensor` with `graph: line`, `history-graph`, `weather-forecast`, `vertical-stack`, `horizontal-stack`, `grid`, `conditional`, Mushroom entity/light/fan/cover/lock cards (drawn as tiles), the Atomic Calendar Revive, Calendar Card Pro and Week Planner calendar cards (drawn as the agenda), `custom:mini-graph-card`, `custom:teamtracker-card`, `custom:vertical-stack-in-card`, `custom:multiple-entity-row`, `custom:banner-card`, camera cards (`custom:webrtc-camera`, `picture-entity`, `picture-glance`) as greyscale snapshots refreshed every 5 minutes, all of HA's energy cards (`energy-date-selection`, `energy-usage-graph`, `energy-solar-graph` with the forecast, `energy-gas-graph`, `energy-water-graph`, `energy-devices-graph`, `energy-devices-detail-graph`, `energy-sankey`, `energy-distribution`, `energy-sources-table` with costs, and the self-sufficiency, solar consumed, carbon consumed and grid neutrality gauges; today, from HA's energy settings and statistics), and the everyday cards `clock` (digital or analog), `light`, `humidifier`, `media-control` (with greyscale artwork), `plant-status`, `alarm-panel` (no keypad: actions that need a code are shown but not tappable), `statistic`, `statistics-graph`, `todo-list` and `shopping-list` (tap an item to tick it), `logbook`, `area` and `entity-filter`.

Tile `features` (`light-brightness`), thermostat − / + and `climate-hvac-modes` buttons, and `state_content` work too, and tapping them calls the matching HA service.

Views can be **sections**, **masonry**, **panel** or **sidebar**. A view taller than the screen is split into pages, without cutting cards in half and keeping section headings with their cards. Swipe up or left for the next page, down or right for the previous one, or tap the arrows on the `‹ 1 / 3 ›` bar at the bottom. The column count follows the screen width as HA's does, and `grid_options.columns` is respected in sections. Anything else falls back to an entity list labelled with its card type.

## Repository layout

| Path | What |
|---|---|
| `src/SuperHA.Core` | HA WebSocket client with auto-reconnect, live state store, demo data source, change throttling. |
| `src/SuperHA.Render` | The renderer: Lovelace parsing, view layouts, e-ink cards, embedded Figtree font. SkiaSharp. |
| `src/SuperHA.Server` | ASP.NET Core app inside the add-on: the preview page, PNG rendering and live updates. |
| `src/SuperHA` | The `net10.0-android` tablet app: full-screen board, screensaver, settings. |
| `frontend/superha-eink.js` | The dashboard e-ink toggle: plain JavaScript that HA loads on dashboard pages. |
| `addon/superha`, `repository.yaml` | Home Assistant add-on repository: the add-on definition, its Dockerfile (builds from the tagged release), docs and changelog. |
| `samples/demo` | Demo states and dashboards, used by tests and by the server when no HA is configured. |
| `tests/` | xUnit tests: a fake HA WebSocket server for the client, and render tests that write preview PNGs. |
| `docs/` | [Architecture](docs/architecture.md), [screensaver](docs/screensaver.md). |

## Building

You need the **.NET SDK 10.0.300+** (pinned in `global.json`). For the tablet app you also need the Android workload (`dotnet workload install android`), **JDK 17** and the **Android SDK** (platform 36).

| Command | What it does |
|---|---|
| `./build.ps1` | Runs all tests, then builds the tablet APK into `artifacts/`. Add `-Install` to install it on the connected tablet with adb. Also takes `-SkipTests`, `-Configuration Debug`, `-JavaHome` and `-AndroidSdk`. |
| `dotnet run --project src/SuperHA.Server --launch-profile demo` | Runs the preview locally at http://localhost:5099 with the demo dashboards. Set `HA_URL` and `HA_TOKEN` to point it at a real HA instead. |

## Installing the add-on (HA OS / Supervised)

[![Add this repository to your Home Assistant](https://my.home-assistant.io/badges/supervisor_add_addon_repository.svg)](https://my.home-assistant.io/redirect/supervisor_add_addon_repository/?repository_url=https%3A%2F%2Fgithub.com%2Funcled1023%2FSuperHA)

1. Click the button above. Or in HA, go to **Settings → Add-ons → Add-on store**, open **⋮ → Repositories** and add `https://github.com/uncled1023/SuperHA`.
2. Find **SuperHA** in the store and install it. HA builds it on your machine from the matching tagged release. That takes a minute or two on x86, and longer on a Raspberry Pi.
3. Start it and switch on **Show in sidebar**.
4. Open **SuperHA** in the sidebar and pick a dashboard, the device and the orientation. Leave it open while you edit the dashboard: it redraws on every save and every state change. Clicking a light or switch toggles it.

New versions show up as a normal add-on update in HA.

### Designing with the e-ink toggle

In the SuperHA panel, click **Add e-ink toggle to dashboards** once, then reload your dashboard pages. Each dashboard's header gets a tablet button that cycles through:

- **Normal**: HA as usual.
- **Side by side**: your dashboard on the left, the Nomad or Manta on the right, with device, orientation and grey-level pickers.
- **E-ink only**: the dashboard area shows only the e-ink version.

It follows the dashboard and view you're on. Stay in edit mode: the e-ink side redraws each time you save a card. Clicking a light or switch in the e-ink picture toggles it.

The toggle is a small script (`frontend/superha-eink.js`) that HA loads on dashboard pages as a dashboard resource. It's served from the add-on's own release tag through jsDelivr, so it always matches the add-on version, and the add-on moves it along when it updates. It's admin-only, because the pictures come through the add-on's ingress. It hooks into HA's dashboard header, which isn't an official extension point, so an HA update could move things. If it can't find the header, the button floats in the bottom-right corner instead. To remove it, click **Remove it** in the SuperHA panel.

## Installing the tablet app

SuperHA is an Android app, not an InkHub plugin. You install it from a computer over the tablet's USB cable with a free tool called **adb**. It takes about five minutes the first time.

**1. Get adb on the computer**

- **Windows**: download [SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools) and unzip it, e.g. to `C:\platform-tools`. Open that folder, type `cmd` in the address bar and press Enter.
- **macOS**: `brew install android-platform-tools` with [Homebrew](https://brew.sh), or use Google's download above.
- **Linux**: `sudo apt install adb` (Debian/Ubuntu), `sudo dnf install android-tools` (Fedora) or `sudo pacman -S android-tools` (Arch).

**2. Download the app**

Get `SuperHA.apk` from the [latest release](../../releases/latest) and put it in the same folder as adb (or anywhere, if adb came from a package manager).

**3. Let the tablet accept it**

On the Supernote, go to **Settings → Security & Privacy → Sideloading** and switch it on. Plug the tablet into the computer and tap **Allow** if it asks about USB debugging.

**4. Install**

```bash
adb devices
```

You should see your tablet's serial number followed by `device`. If it says `unauthorized`, tap Allow on the tablet. Then:

```bash
adb install -r SuperHA.apk
```

It answers **Success**. The same command installs updates later, and your settings are kept.

**5. Connect it to Home Assistant**

1. In HA, open your profile → **Security** → **Long-lived access tokens**, create one (e.g. "Supernote") and copy it.
2. On the tablet, open **SuperHA** and tap the **gear** at the top right (or long-press anywhere) for Settings. Enter your HA URL, e.g. `http://<your-HA-IP>:8123`. An IP address is safest, because the tablet may not resolve `.local` names.
3. Tokens are long, so rather than typing it on e-ink, tap the token field and send it from the computer while the tablet is still plugged in:
   ```bash
   adb shell input text "PASTE_TOKEN_HERE"
   ```
4. Tap **Connect & list dashboards**, pick the dashboard and the view, then **Save**.

To show the board while the tablet is idle on its charger, grant SuperHA one permission over adb and switch on **Screensaver** in its Settings: see [docs/screensaver.md](docs/screensaver.md). To remove the app, uninstall it from the tablet's app list, or run `adb uninstall io.github.uncled1023.superha`.

**Building it yourself** (Windows, with the .NET 10 SDK, Android workload, JDK 17 and Android SDK): `./build.ps1 -Install` builds the APK and installs it on a plugged-in tablet.

## Releasing

HA builds the add-on from the git tag `v<version>`, so a release is:

1. Bump `version` in `addon/superha/config.yaml` (and `ApplicationDisplayVersion` / `ApplicationVersion` in `src/SuperHA/SuperHA.csproj`), and add an entry to `addon/superha/CHANGELOG.md`.
2. Commit, then tag and push: `git tag v0.3.0 && git push && git push --tags`.
3. Build the APK with `./build.ps1` and attach it to the GitHub release as `SuperHA.apk`: `cp artifacts/io.github.uncled1023.superha-Signed.apk artifacts/SuperHA.apk && gh release create v0.3.0 artifacts/SuperHA.apk --notes-file addon/superha/CHANGELOG.md`. Always build it on the same machine: updates must be signed with the same key as the installed app.

To try unreleased add-on changes, run the preview locally against your HA instead: set `HA_URL` and `HA_TOKEN` and use `dotnet run --project src/SuperHA.Server`.

## Security notes

- The tablet stores the token in the app's private storage. That token can control your home, so create it under a dedicated HA user if you can, and revoke it if the tablet is lost.
- The add-on talks to HA only through the Supervisor and opens no ports on your network. Its panel is reached through HA's own login (ingress).
- Cleartext `http://` is allowed on the tablet because most home HA installs use it.

## Roadmap

- [x] Run in a real HA OS install
- [x] Run on a real Nomad
- [x] Screensaver mode on a real Nomad (while charging)
- [ ] Preview unsaved edits from the card editor
- [x] Icons (Material Design Icons, as HA uses)
- [x] History graphs for `sensor`, `history-graph` and mini-graph-card, plus `weather-forecast`
- [x] Energy cards: all of HA's, including gas, water, devices, sources table with costs, and the gauges
- [x] Everyday cards: clock, light, humidifier, media control, plant, alarm panel, statistic(s), to-do list, logbook, area, entity filter
- [ ] Picking another day or week for the energy cards; a code keypad for the alarm panel
- [x] Pages for views taller than the screen
- [x] Switch views (tabs) from the header
- [x] Thermostat and light controls (set temperature or brightness by tapping)
- [ ] More custom cards (Mushroom templates, mini-graph-card)
- [ ] Proper release signing; versioned add-on images

## Support

SuperHA is free and built in spare time. If it's useful to you, you can [sponsor its development on GitHub](https://github.com/sponsors/uncled1023). Bug reports and ideas in the issues are just as welcome.

## Licence

MIT, see [LICENSE](LICENSE). Bundled third-party assets:

- **Figtree** font: SIL Open Font License ([src/SuperHA.Render/Fonts/OFL-Figtree.txt](src/SuperHA.Render/Fonts/OFL-Figtree.txt)).
- **Material Design Icons** 7.4.47 webfont by [Pictogrammers](https://pictogrammers.com): Apache 2.0 ([src/SuperHA.Render/Icons/LICENSE-MaterialDesignIcons.txt](src/SuperHA.Render/Icons/LICENSE-MaterialDesignIcons.txt)). `mdi-map.tsv` (icon name → glyph) is generated from the same release's `materialdesignicons.css`.
