# SuperHA: notes for Claude

Home Assistant dashboards on a Supernote Nomad e-ink tablet, all in C# / .NET 10. A shared SkiaSharp renderer (`SuperHA.Render`) is used both by the sideloaded Android app and by an HA OS add-on, which shows a live e-ink preview in the HA sidebar. Dashboards are designed in HA; each Lovelace card type gets a native e-ink version. Read `docs/architecture.md` first.

## Layout
- `src/SuperHA.Core`: HA WebSocket client, `HaConnection` (reconnecting), `StateStore`, `DemoSource`, `ChangeThrottle`. No UI.
- `src/SuperHA.Render`: Lovelace parsing (`Layout/`), cards (`Cards/`), `DashboardRenderer`, `Theme` (embedded Figtree font). Must stay platform-neutral.
- `src/SuperHA.Server`: ASP.NET Core minimal API plus `wwwroot/index.html`, served through HA ingress, so every URL must be relative.
- `frontend/superha-eink.js`: dashboard e-ink toggle, plain JS with no build step. Loaded via jsDelivr from the release tag, so changes only reach HA with a new tag. It hooks HA's private DOM (`home-assistant-main` > `ha-panel-lovelace` > `hui-root` > `.action-items` / `#view`); re-check against new HA versions. Run `node --check` on it after editing.
- `src/SuperHA`: Android app (`BoardView` hosts an `SKCanvasView`; `DashboardController` drives it).
- `addon/superha` + `repository.yaml`: HA add-on repository. The Dockerfile clones and builds the git tag `v<config.yaml version>` from GitHub, because the add-on build context is only that folder.
- `samples/demo`: demo states and dashboards, used by tests and by the server's demo mode.

## Commands
- `./build.ps1`: all tests, then the APK in `artifacts/`. `-Install` adb-installs it, `-SkipTests` skips the tests. It finds JDK 17 itself, so an older Java first on PATH doesn't matter.
- Add-on release: bump `version` in `addon/superha/config.yaml`, add to its `CHANGELOG.md`, commit, `git tag v<version>`, push with tags. The tag must exist before HA can build it.
- Local preview: `dotnet run --project src/SuperHA.Server --launch-profile demo` (http://localhost:5099), or the `superha-preview-demo` entry in `.claude/launch.json`. Set `HA_URL` and `HA_TOKEN` to use a real HA instead of the demo data.
- After touching cards or layouts, run `dotnet test tests/SuperHA.Render.Tests` and look at the PNGs in `tests/SuperHA.Render.Tests/bin/Debug/net10.0/previews/`.
- No CI: builds are local only, by the owner's choice. Don't add a GitHub Actions workflow.
- The repo is public: never commit tokens, HA addresses, or details of the developer's machine or network.

## Constraints
- The Android app is fully trimmed: typed JSON goes through `HaJsonContext`, and raw Lovelace config stays as `JsonElement`. No reflection-based `JsonSerializer` calls in Core or Render.
- Cards draw in layout units (1 unit = 2 px on Supernote ≈ 1 CSS px). Keep HA's sizes and defaults where they exist (tile 56–64 units tall, 12-column section grid).
- E-ink: black, white and `Theme` greys only. No animation. Colour meaning must be shown another way (fill, words, marks). Every redraw goes through a `ChangeThrottle`.
- Unknown cards must degrade to `FallbackCard`, never throw or vanish.
- Give Android components explicit `Name = "io.github.uncled1023.superha.X"`.
- The HA token is a full-control credential: never log it or put it in exceptions or URLs.
