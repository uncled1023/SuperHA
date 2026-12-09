using Android.Service.Dreams;

namespace SuperHA;

/// <summary>
/// Shows the board as an Android screensaver ("Daydream") when the tablet goes idle.
///
/// Android only starts a dream while charging or docked (the Nomad's firmware keeps it that way),
/// and the Supernote has no screensaver menu, so it's switched on from SuperHA's Settings after a
/// one-time adb grant, or over adb directly (see docs/screensaver.md). Verified on a Nomad.
/// </summary>
[Service(
    Name = "io.github.uncled1023.superha.DashboardDreamService",
    Label = "@string/app_name",
    Exported = true,
    Permission = "android.permission.BIND_DREAM_SERVICE")]
[IntentFilter(["android.service.dreams.DreamService"], Categories = ["android.intent.category.DEFAULT"])]
public class DashboardDreamService : DreamService
{
    private DashboardController? _controller;

    public override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        Fullscreen = true;
        Interactive = true; // taps toggle tiles; set false to have any touch dismiss the dream
        ScreenBright = false;

        var board = new BoardView(this);
        board.LongPressed += (_, _) => Finish();
        _controller = new DashboardController(this, board);
        // The gear: leave the screensaver for Settings.
        _controller.SettingsRequested += () =>
        {
            StartActivity(new Android.Content.Intent(this, typeof(SettingsActivity)).AddFlags(Android.Content.ActivityFlags.NewTask));
            Finish();
        };
        SetContentView(board);
    }

    public override void OnDreamingStarted()
    {
        base.OnDreamingStarted();
        _controller?.Start();
    }

    public override void OnDreamingStopped()
    {
        _controller?.Stop();
        base.OnDreamingStopped();
    }

    public override void OnDetachedFromWindow()
    {
        _controller?.Dispose();
        _controller = null;
        base.OnDetachedFromWindow();
    }
}
