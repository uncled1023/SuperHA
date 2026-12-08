# SuperHA

A **Home Assistant dashboard for the Supernote** Nomad (and Manta). When the tablet isn't being used to write, it becomes an e-ink wall panel for your home, drawn in crisp black and white from a dashboard you design in Home Assistant itself. A companion **Home Assistant add-on** shows you exactly what the tablet will display, live, while you edit.

<p align="center"><img src="docs/preview-nomad.png" width="45%" alt="A sections dashboard on the Nomad"> <img src="docs/preview-manta-landscape.png" width="52%" alt="A classic dashboard on the Manta, on its side"></p>

*Not made by or affiliated with Ratta / Supernote or Nabu Casa / Home Assistant.*

> **Status: v0.2, untested on hardware.** The renderer, the add-on preview and the tablet app all build and pass their tests, and the preview has been tried against demo data. Nothing has run on a real Nomad or inside a real HA yet. See [Roadmap](#roadmap).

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

`entities`, `glance`, `tile`, `button`, `heading`, `markdown` (plain text; templates aren't evaluated), `entity`, `sensor` (value only for now), `gauge`, `thermostat`, `vertical-stack`, `horizontal-stack`, `grid`, `conditional`, and Mushroom entity/light/fan/cover/lock cards (drawn as tiles).

Views can be **sections**, **masonry**, **panel** or **sidebar**. The column count follows the screen width as HA's does, and `grid_options.columns` is respected in sections. Anything else falls back to an entity list labelled with its card type.

## Repository layout

| Path | What |
|---|---|
| `src/SuperHA.Core` | HA WebSocket client with auto-reconnect, live state store, demo data source, change throttling. |
| `src/SuperHA.Render` | The renderer: Lovelace parsing, view layouts, e-ink cards, embedded Figtree font. SkiaSharp. |
| `src/SuperHA.Server` | ASP.NET Core app inside the add-on: the preview page, PNG rendering and live updates. |
| `src/SuperHA` | The `net10.0-android` tablet app: full-screen board, screensaver, settings. |
| `addon/superha` | Home Assistant add-on definition (`config.yaml`, `Dockerfile`, docs). |
| `samples/demo` | Demo states and dashboards, used by tests and by the server when no HA is configured. |
| `tests/` | xUnit tests: a fake HA WebSocket server for the client, and render tests that write preview PNGs. |
| `docs/` | [Architecture](docs/architecture.md), [screensaver](docs/screensaver.md). |

## Building

You need the **.NET SDK 10.0.300+** (pinned in `global.json`). For the tablet app you also need the Android workload (`dotnet workload install android`), **JDK 17** and the **Android SDK** (platform 36).

| Command | What it does |
|---|---|
| `./build.ps1` | Runs all tests, then builds the tablet APK into `artifacts/`. Add `-Install` to install it on the connected tablet with adb. Also takes `-SkipTests`, `-Configuration Debug`, `-JavaHome` and `-AndroidSdk`. |
| `./deploy-addon.ps1` | Builds the add-on into `addon/superha` (about 24 MB). Add `-Target \\homeassistant.local\addons` to copy it to HA as well. |
| `dotnet run --project src/SuperHA.Server --launch-profile demo` | Runs the preview locally at http://localhost:5099 with the demo dashboards. Set `HA_URL` and `HA_TOKEN` to point it at a real HA instead. |

## Installing the add-on (HA OS)

1. In HA, install and start the **Samba share** add-on, so the `addons` share is reachable from your PC.
2. On the PC, run:
   ```powershell
   ./deploy-addon.ps1 -Target \\homeassistant.local\addons
   ```
3. In HA, go to **Settings → Add-ons → Add-on store**, open **⋮** and choose **Check for updates**. **SuperHA** appears under **Local add-ons**. Install and start it, and switch on **Show in sidebar**.
4. Open **SuperHA** in the sidebar and pick a dashboard, the device and the orientation. Leave it open while you edit the dashboard: it redraws on every save and every state change. Clicking a light or switch toggles it.

To update later, run the script again, then press **Rebuild** on the add-on's page.

## Installing the tablet app

1. On the Supernote, go to **Settings → Security & Privacy → Sideloading** and switch it on. Connect the tablet over USB and allow USB debugging.
2. Run `./build.ps1 -Install`.
3. Open **SuperHA** and **long-press** anywhere to open Settings. Enter your HA URL (an IP address is safest, e.g. `http://192.168.1.10:8123`) and a **long-lived access token** (HA profile → Security). Tap **Connect & list dashboards**, pick the dashboard and the view, then **Save**.

To show it when the tablet is idle, see [docs/screensaver.md](docs/screensaver.md). To remove it: `adb uninstall io.github.uncled1023.superha`.

## Security notes

- The tablet stores the token in the app's private storage. That token can control your home, so create it under a dedicated HA user if you can, and revoke it if the tablet is lost.
- The add-on talks to HA only through the Supervisor and opens no ports on your network. Its panel is reached through HA's own login (ingress).
- Cleartext `http://` is allowed on the tablet because most home HA installs use it.

## Roadmap

- [ ] Run on a real Nomad and in a real HA OS install. Fix whatever that turns up.
- [ ] Icons (Material Design Icons, as HA uses)
- [ ] History graphs for `sensor` / `history-graph`, plus `weather-forecast` and the energy cards
- [ ] Pages: swipe between views, or split a view that's taller than the screen
- [ ] Thermostat and light controls (set temperature or brightness by tapping)
- [ ] More custom cards (Mushroom templates, mini-graph-card)
- [ ] Proper release signing; versioned add-on images

## Licence

MIT, see [LICENSE](LICENSE). The Figtree font is under the SIL Open Font License ([src/SuperHA.Render/Fonts/OFL-Figtree.txt](src/SuperHA.Render/Fonts/OFL-Figtree.txt)).
