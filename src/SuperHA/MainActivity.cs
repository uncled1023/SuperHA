using Android.Content;
using Android.Content.PM;
using Android.Views;

namespace SuperHA;

/// <summary>
/// The board, full screen. While open it keeps the tablet awake, like SuperBoard; leaving it
/// any other way than the power button closes it so it never lingers behind the Supernote UI.
/// Long-press anywhere for Settings.
/// </summary>
[Activity(
    Name = "io.github.uncled1023.superha.MainActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    Theme = "@android:style/Theme.Material.Light.NoActionBar.Fullscreen",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden)]
public class MainActivity : Activity
{
    private BoardView? _board;
    private DashboardController? _controller;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn | WindowManagerFlags.Fullscreen);

        _board = new BoardView(this);
        _board.LongPressed += (_, _) => StartActivity(new Intent(this, typeof(SettingsActivity)));
        _controller = new DashboardController(this, _board);
        _controller.SettingsRequested += () => StartActivity(new Intent(this, typeof(SettingsActivity)));
        SetContentView(_board);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _controller?.Start(); // re-reads settings, so changes made in Settings apply on return
    }

    protected override void OnPause()
    {
        _controller?.Stop();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _controller?.Dispose();
        base.OnDestroy();
    }
}
