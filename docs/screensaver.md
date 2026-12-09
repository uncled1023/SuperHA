# Showing the board when the tablet is idle

The Supernote has no screensaver menu, but it runs Android 11, which can show a screensaver (a "dream") when the tablet goes idle on its charger. SuperHA ships one, `DashboardDreamService`, and it works on a Nomad: the board appears, taps on tiles work, and a long-press goes back to the Supernote.

## Switch it on

### From SuperHA's Settings (recommended)

Android only lets an app change the screensaver after it's been given permission once, over adb. Connect the tablet to a computer with **Sideloading** on and run:

```bash
adb shell pm grant io.github.uncled1023.superha android.permission.WRITE_SECURE_SETTINGS
```

Then open SuperHA's Settings (the gear next to the clock) and tap **Turn on** under **Screensaver**. **Try it now** starts it right away. The permission survives app updates, but not uninstalling the app.

### Over adb only

The same thing as **Turn on**, without the grant:

```bash
adb shell "settings put secure screensaver_components io.github.uncled1023.superha/io.github.uncled1023.superha.DashboardDreamService; settings put secure screensaver_enabled 1; settings put secure screensaver_activate_on_sleep 1"
```

Start it right away to check:

```bash
adb shell am start -n com.android.systemui/.Somnambulator
```

To turn it off again:

```bash
adb shell settings put secure screensaver_activate_on_sleep 0
```

## What to expect

- **Only while charging.** The firmware doesn't allow screensavers on battery, so a wall panel should stay on its charger. On battery the tablet sleeps and shows the Supernote sleep screen as usual.
- **When it starts:** after the tablet's own sleep time with no touches (the Supernote's auto-sleep setting, 30 minutes out of the box). Settings shows the current wait.
- **While it shows:** the board updates live, taps on tiles work, the tabs and pages work, the gear opens Settings, and a **long-press** anywhere goes back to the Supernote.

## Why not the sleep screen?

The Supernote's sleep picture lives in a system folder (`/data/vendor/eink/`) in its own image format, so changing it takes root. The **Last Viewed Page** sleep option is documented for Supernote's own notes and documents, not other apps. The screensaver is the way to keep the board showing without rooting the tablet.
