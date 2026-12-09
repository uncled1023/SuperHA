# Architecture

## Goals

1. Show a Home Assistant dashboard on a Supernote e-ink tablet, in a form that suits e-ink.
2. Design that dashboard in Home Assistant, not on the tablet.
3. See, inside HA, exactly what the tablet will show.

The answer to all three is **one renderer, run in two places**, driven by **HA's own dashboard config**.

## Pieces

```
SuperHA.Core      HA WebSocket client, StateStore, HaConnection (reconnects), DemoSource, ChangeThrottle
   ▲
SuperHA.Render    Lovelace parsing → cards → layouts → SkiaSharp canvas      (net10.0, no platform code)
   ▲                         ▲
SuperHA (Android app)     SuperHA.Server (HA add-on: preview page, PNGs, live updates)
```

`SuperHA.Render` has no Android or ASP.NET code in it. Both hosts give it an `SKCanvas`, a pixel size, a scale and a state lookup, and get back the tap targets.

## Why the output matches

- **Same code.** Both hosts call `DashboardRenderer.Render`.
- **Same font.** Figtree is embedded in the assembly and loaded from there, never from the OS. Weights are picked on its variable `wght` axis (400 / 550 / 700). Its default instance is 300, which is too thin for e-ink.
- **Same units.** Cards are drawn in *layout units*: 1 unit = 2 px on the Supernote's 300 ppi panels. That's about the physical size of one CSS pixel on a phone, so HA's sizes carry over directly. The tablet works out the scale from its screen density (`xdpi / 150`), and the add-on uses the device profile (`Nomad` 1404 × 1872, `Manta` 1920 × 2560, both at scale 2).
- **Same greys.** The preview can snap its output to the panel's 16 grey levels (`SnapToEinkGreys`).

What can still differ is anti-aliasing between Skia's Linux and Android builds, at the sub-pixel level.

## From config to screen

1. `IDashboardSource.GetDashboardConfigAsync(url_path)` returns the raw Lovelace JSON. This is the `lovelace/config` WebSocket command, cached and dropped on `lovelace_updated`.
2. `Dashboard.Parse` builds views, and each card goes through `CardFactory.Create`, keyed on its `type`. Unknown types become a `FallbackCard`, which digs out every entity id in the card's config and lists them.
3. `ViewLayout` places cards the way HA does at that width:
   - **masonry**: columns = floor(width / 300), at most `max_columns`. Each card goes into the shortest column.
   - **sections**: columns = floor(width / 320). Sections are packed masonry-style. Inside a section, cards sit in a 12-column grid using `grid_options.columns` (or the old `layout_options.grid_columns × 3`), with per-card defaults (tile 6, button 3, others 12).
   - **panel**: the first card fills the view.
   - Content taller than the screen is clipped and marked "More below". Paging is on the roadmap.
4. Each card has `Measure(width) → height` and `Draw(rect)`. Cards report tap targets (`HitRegion`, in device pixels, clipped to the screen) for toggleable entities. `tap_action` is respected (`toggle`, `none`).

## Data beyond states

Drawing is synchronous, but some cards need data that has to be fetched first. A card declares it in `Card.Needs` (a `CalendarNeed`, `HistoryNeed`, `ForecastNeed` and so on; `Card.NeedsFor(states)` when it depends on live states, like a media player's artwork), and the host collects the needs of every card in the view, including those inside stacks and grids (`View.AllCards()`). `DataCache.PrepareAsync` fetches them, and the result goes into `RenderOptions.Data`.

| Need | Source | Cached for |
|---|---|---|
| Calendar events | `calendar.get_events` (`call_service` with `return_response`) | 10 min, or until that calendar entity changes state (it does as events start and end) |
| History | `history/history_during_period` (minimal response, no attributes) | 5 min; graphs add the live state at "now" themselves |
| Forecast | `weather.get_forecasts` (`call_service` with `return_response`) | 30 min, or until the weather entity changes |
| Energy (today) | `energy/get_prefs` and `energy/info` (costs HA makes from prices), then `recorder/statistics_during_period` (type `change`, kWh) for every source, device and cost: hourly since midnight, plus 5-minute rows for the hour the hourly ones don't cover yet. Also `energy/fossil_energy_consumption` when CO2 Signal is set up, and `energy/solar_forecast` when a forecast is | 5 min |
| Statistics | `recorder/statistics_during_period` (statistics-graph) and `recorder/statistic_during_period` (statistic card) | 10 min |
| To-do items | `todo/item/list` | 10 min, or until the list entity changes state (its state is the open item count) |
| Logbook | `logbook/get_events` | 5 min; state changes are added as they happen |
| Areas | `config/area_registry/list`, `config/entity_registry/list_for_display`, `config/device_registry/list` | 30 min |
| Pictures | `entity_picture` over HTTP: `/api/...` paths with the token, absolute URLs without it | while still in use (a new track has a new URL) |
| Camera still | REST `/api/camera_proxy/<camera>` next to the WebSocket (`http://supervisor/core/api/...` in the add-on), same token; decoded to 8-bit grey, max 1200 px wide | 5 min |

Taps can do more than toggle: a `HitRegion` with `TapAction.Service` carries a `ServiceCall` (domain, service, entity, data), e.g. `light.turn_on {"brightness_pct": 60}` from a brightness bar. The tablet and the add-on's `/api/tap` both pass it to `IDashboardSource.CallServiceAsync`.

## E-ink rules the cards follow

- Black, white and a few greys only (`Theme.Ink / Soft / Rule / Wash`). No shadows, gradients or animation.
- **Colour becomes something else.** "On" means a solid black tile or a filled dot. Heating or cooling is written in words. Gauge severity is carried by the value.
- Redraw only when something on screen changed. The tablet works out which entities the current view mentions and ignores changes to all others. Changes are batched by `ChangeThrottle`: at most one redraw per 5 s on the tablet and one per second for the preview. Plus one redraw a minute for the clock.

## The dashboard toggle

`frontend/superha-eink.js` is loaded by HA's frontend on every page, once added as a dashboard resource (`lovelace/resources/create`, done from the add-on panel). On dashboard pages, for admin users, it:

1. Puts a button in `hui-root`'s `.action-items`, falling back to a floating button.
2. Finds the add-on (`supervisor/api` `/addons`), takes its `ingress_entry`, and opens an ingress session (`/ingress/session`, renewed every minute through `/ingress/validate_session`), exactly as HA's own add-on panels do.
3. Shows `render.png` for the current dashboard and view (taken from the URL; `view` may be a path or an index), and reloads it on each tick of the add-on's `/events` stream.
4. For side by side, adds a right margin to `hui-root`'s `#view` container, so the dashboard reflows instead of hiding under the panel.

The resource URL points at jsDelivr for the release tag (`…/SuperHA@v<version>/frontend/superha-eink.js`). The add-on image carries its version in `SUPERHA_VERSION`, and on every connect the add-on moves an installed resource to its own version.

## Data flow

- **Add-on**: `HaConnection.ForSupervisor(SUPERVISOR_TOKEN)` → `ws://supervisor/core/websocket` (needs `homeassistant_api: true`). The page is served through HA ingress, so every URL is relative. `/events` is a Server-Sent Events stream that ticks on each throttled change, and the page then reloads `render.png`. `POST /api/tap` re-renders to find the tap target and calls `homeassistant.toggle`.
- **Tablet**: `HaConnection` to `ws(s)://<HA>/api/websocket` with a long-lived token. It subscribes to `state_changed` and `lovelace_updated`, then loads `get_states`. It reconnects with backoff (2 s doubling to 60 s), or waits 1 min after a bad token so HA doesn't ban the IP.
- **Development**: with no HA configured, the server uses `DemoSource` (`samples/demo`). `HA_URL` + `HA_TOKEN` point it at a real HA.

## Adding a card

1. Add a class in `src/SuperHA.Render/Cards/` deriving from `Card`. Read the config with the `Str/Num/Bool/Obj/Arr` helpers, which tolerate missing or odd fields.
2. Register its `type` in `CardFactory.Create`.
3. Add it to `samples/demo/dashboard-*.json`, run the render tests, and look at the PNGs in `tests/SuperHA.Render.Tests/bin/Debug/net10.0/previews/`. You can also run the server in demo mode.
