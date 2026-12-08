# SuperHA: notes for Claude

Home Assistant dashboard for the Supernote Nomad e-ink tablet. Sideloaded Android APK written in C# on .NET 10 (`net10.0-android`), modelled on SuperBoard (https://github.com/weedwhitesandwine/SuperBoard, which is Java, no Gradle).

## Layout
- `src/SuperHA.Core`: pure `net10.0` logic (HA REST client, models, formatting). Put anything testable here, not in the Android project.
- `src/SuperHA`: Android app. `BoardView` draws everything on a Canvas. `DashboardController` owns the polling loop and is shared by `MainActivity` and `DashboardDreamService`.
- `tests/SuperHA.Core.Tests`: xUnit (v2).

## Commands
- Build everything: `./build.ps1` (runs the tests, then publishes the APK to `artifacts/`; `-Install` adb-installs it, `-SkipTests` skips the tests). It finds JDK 17 itself, so an older Java first on PATH doesn't matter.
- Tests only: `dotnet test tests/SuperHA.Core.Tests`
- No CI: builds are local only, by the owner's choice. Don't add a GitHub Actions workflow.

## Constraints
- The app is fully trimmed (`TrimMode=full`): all JSON goes through `HaJsonContext` (source-generated). Never use reflection-based `JsonSerializer` overloads.
- Give Android components explicit `Name = "io.github.uncled1023.superha.X"` so adb commands and docs don't depend on .NET's crc-hashed class names.
- E-ink: pure black and white, no animations, redraw only on data change. Nomad is 1404 × 1872 at 300 ppi; Manta is 1920 × 2560.
- The HA token is a full-control credential: never log it or put it in exceptions or URLs.
