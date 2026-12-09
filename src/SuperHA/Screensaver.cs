using Android.Content;
using Android.Content.PM;
using Secure = Android.Provider.Settings.Secure;
using SystemSettings = Android.Provider.Settings.System;

namespace SuperHA;

/// <summary>
/// Reads and switches Android's screensaver ("dream") settings so the board shows while the tablet
/// is idle on its charger. The Supernote has no screensaver menu, so switching from the app needs
/// WRITE_SECURE_SETTINGS, granted once over adb (<see cref="GrantCommand"/>). Android only starts
/// a dream while charging or docked; on battery the tablet sleeps as usual.
/// </summary>
internal static class Screensaver
{
    private const string Enabled = "screensaver_enabled";
    private const string Components = "screensaver_components";
    private const string DefaultComponent = "screensaver_default_component";
    private const string OnCharge = "screensaver_activate_on_sleep"; // "while charging" in Android's menu

    public const string Component = "io.github.uncled1023.superha/io.github.uncled1023.superha.DashboardDreamService";
    public const string GrantCommand = "adb shell pm grant io.github.uncled1023.superha android.permission.WRITE_SECURE_SETTINGS";

    public enum State { On, Off, OtherScreensaver, Unknown }

    public static State Read(Context context)
    {
        try
        {
            var resolver = context.ContentResolver!;
            var ours = (Secure.GetString(resolver, Components) ?? "").Split(',').Contains(Component);
            if (!ours) return State.OtherScreensaver;
            var on = Secure.GetInt(resolver, Enabled, 0) == 1 && Secure.GetInt(resolver, OnCharge, 0) == 1;
            return on ? State.On : State.Off;
        }
        catch (Exception)
        {
            return State.Unknown; // a firmware that hides these settings from apps
        }
    }

    /// <summary>How long the tablet waits before sleeping (and so before the screensaver starts).</summary>
    public static TimeSpan? IdleTime(Context context)
    {
        try
        {
            var ms = SystemSettings.GetInt(context.ContentResolver!, SystemSettings.ScreenOffTimeout, -1);
            return ms > 0 ? TimeSpan.FromMilliseconds(ms) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static bool CanSwitch(Context context) =>
        context.CheckSelfPermission("android.permission.WRITE_SECURE_SETTINGS") == Permission.Granted;

    /// <summary>Turns the screensaver on with SuperHA as it, or back to the firmware's own default.</summary>
    public static bool Set(Context context, bool on)
    {
        try
        {
            var resolver = context.ContentResolver!;
            if (on)
            {
                Secure.PutString(resolver, Components, Component);
                Secure.PutInt(resolver, Enabled, 1);
                Secure.PutInt(resolver, OnCharge, 1);
            }
            else
            {
                Secure.PutInt(resolver, OnCharge, 0);
                var fallback = Secure.GetString(resolver, DefaultComponent);
                if (!string.IsNullOrEmpty(fallback)) Secure.PutString(resolver, Components, fallback);
            }
            return true;
        }
        catch (Exception)
        {
            return false; // permission not granted, or the firmware refused
        }
    }

    /// <summary>Starts the chosen screensaver now, the same way Android's own "Start now" does.</summary>
    public static bool StartNow(Context context) =>
        TryStart(context, new Intent().SetClassName("com.android.systemui", "com.android.systemui.Somnambulator"));

    /// <summary>Android's own screensaver page, if the firmware still has it (no adb needed there).</summary>
    public static Intent SystemSettingsIntent => new(Android.Provider.Settings.ActionDreamSettings);

    public static bool HasSystemSettings(Context context) =>
        context.PackageManager?.ResolveActivity(SystemSettingsIntent, 0) is not null;

    public static bool TryStart(Context context, Intent intent)
    {
        try
        {
            context.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }
}
