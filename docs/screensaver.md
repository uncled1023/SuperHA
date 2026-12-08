# Showing the board when the tablet is idle

The Supernote has no screensaver menu, but it runs Android, which can show a screensaver (a "dream") after the screen timeout. SuperHA ships one: `DashboardDreamService`.

> **Untested on Chauvet firmware.** Verifying this on a Nomad is the first item on the roadmap. Everything below is standard Android behaviour.

## Switch it on (once, over adb)

```bash
adb shell settings put secure screensaver_enabled 1
```

```bash
adb shell settings put secure screensaver_components io.github.uncled1023.superha/io.github.uncled1023.superha.DashboardDreamService
```

```bash
adb shell settings put secure screensaver_activate_on_sleep 1
```

```bash
adb shell settings put secure screensaver_activate_on_dock 1
```

To start the screensaver right away and test it (this works on most Android builds):

```bash
adb shell am start -n com.android.systemui/.Somnambulator
```

To turn it off again:

```bash
adb shell settings put secure screensaver_enabled 0
```

## What to expect

- Stock Android only starts a dream **while the tablet is charging** (or docked) and the screen timeout runs out. On battery, the tablet sleeps as usual. A permanent wall panel should stay on its charger anyway.
- While the dream is showing, tapping a light or switch tile toggles it. **Long-press** anywhere to dismiss the dream and go back to the Supernote.
- If Chauvet doesn't honour dreams, the fallback is the full-screen app, which holds the screen on while it's open.

## Other ideas worth checking on the device

- **Sleep-screen image**: the Supernote shows a custom image from `MyStyle` while asleep. SuperHA could write a rendered PNG of the board there on a schedule. It would only be as fresh as the last time the tablet went to sleep, but it uses no power while asleep.
- **Accessibility-free idle detection**: an app can't see other apps' touch input without an accessibility service. The dream route avoids needing one.
