using Android.Text;
using Android.Views;
using Android.Widget;
using SuperHA.Core.HomeAssistant;

namespace SuperHA;

/// <summary>
/// Connection settings and dashboard choice. The board's content is designed in Home Assistant
/// itself (and previewed with the SuperHA add-on), so all the tablet needs is where to look.
/// </summary>
[Activity(
    Name = "io.github.uncled1023.superha.SettingsActivity",
    Label = "SuperHA Settings",
    Exported = false,
    WindowSoftInputMode = SoftInput.AdjustResize | SoftInput.StateHidden,
    Theme = "@android:style/Theme.Material.Light.NoActionBar.Fullscreen")]
public class SettingsActivity : Activity
{
    private AppSettings _settings = null!;
    private EditText _url = null!, _token = null!, _view = null!;
    private Spinner _dashboard = null!;
    private TextView _status = null!, _saverStatus = null!, _saverHelp = null!;
    private LinearLayout _saverButtons = null!;
    private List<DashboardInfo> _dashboards = [];

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _settings = new AppSettings(this);

        var form = new LinearLayout(this) { Orientation = Orientation.Vertical };
        form.SetPadding(48, 48, 48, 48);

        _url = Field(form, "Home Assistant URL", _settings.BaseUrl,
            InputTypes.ClassText | InputTypes.TextVariationUri, "http://<your-HA-IP>:8123");
        _token = Field(form, "Long-lived access token", _settings.Token,
            InputTypes.ClassText | InputTypes.TextVariationPassword, "HA profile → Security → Long-lived access tokens");

        form.AddView(Label("Dashboard"));
        _dashboard = new Spinner(this);
        form.AddView(_dashboard);
        // Until a connection test lists the real dashboards, show the saved one.
        SetDashboards([new DashboardInfo(_settings.DashboardPath.Length == 0 ? null : _settings.DashboardPath,
            _settings.DashboardPath.Length == 0 ? "Overview (default)" : _settings.DashboardPath)]);

        _view = Field(form, "View number (1 = first tab)", (_settings.ViewIndex + 1).ToString(), InputTypes.ClassNumber, "1");

        var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        buttons.AddView(Button("Connect & list dashboards", () => _ = TestAsync()));
        buttons.AddView(Button("Save", Save));
        buttons.AddView(Button("Cancel", Finish));
        form.AddView(buttons);

        _status = new TextView(this) { TextSize = 18 };
        form.AddView(_status);

        // The screensaver: the board while the tablet is idle on its charger.
        var heading = Label("Screensaver");
        heading.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
        heading.SetPadding(0, 48, 0, 8);
        form.AddView(heading);
        _saverStatus = new TextView(this) { TextSize = 18 };
        form.AddView(_saverStatus);
        _saverButtons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        form.AddView(_saverButtons);
        _saverHelp = new TextView(this) { TextSize = 16 };
        _saverHelp.SetTextIsSelectable(true);
        form.AddView(_saverHelp);

        var scroll = new ScrollView(this);
        scroll.AddView(form);
        SetContentView(scroll);
    }

    protected override void OnResume()
    {
        base.OnResume();
        ShowScreensaver(); // also after coming back from Android's own screensaver page
    }

    private void ShowScreensaver()
    {
        var state = Screensaver.Read(this);
        var idle = Screensaver.IdleTime(this);
        var after = idle is { } t ? $" after {(t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0} min" : $"{t.TotalSeconds:0} s")} untouched" : "";
        _saverStatus.Text = state switch
        {
            Screensaver.State.On => $"On. While the tablet is charging, the board shows{after} instead of the sleep screen. Long-press it to go back to the Supernote.",
            Screensaver.State.Off => "Off.",
            Screensaver.State.OtherScreensaver => "Off. Turn it on to show the board while the tablet is idle on its charger.",
            _ => "Can't read the screensaver settings on this firmware.",
        };

        _saverButtons.RemoveAllViews();
        var canSwitch = Screensaver.CanSwitch(this);
        if (canSwitch)
        {
            var on = state == Screensaver.State.On;
            _saverButtons.AddView(Button(on ? "Turn off" : "Turn on", () =>
            {
                if (!Screensaver.Set(this, !on)) _status.Text = "Android refused to change the screensaver settings.";
                ShowScreensaver();
            }));
        }
        if (state == Screensaver.State.On)
            _saverButtons.AddView(Button("Try it now", () =>
            {
                if (!Screensaver.StartNow(this)) _status.Text = "This firmware can't start the screensaver on demand.";
            }));
        if (!canSwitch && Screensaver.HasSystemSettings(this))
            _saverButtons.AddView(Button("Android screensaver settings", () => Screensaver.TryStart(this, Screensaver.SystemSettingsIntent)));

        _saverHelp.Text = canSwitch
            ? "The screensaver only starts while charging; on battery the tablet sleeps as usual. The wait is the tablet's own sleep time."
            : "The Supernote has no screensaver menu. To switch it from here, connect the tablet to a computer with Sideloading on and run this once:\n\n" + Screensaver.GrantCommand;
    }

    private TextView Label(string text) => new(this) { Text = text, TextSize = 18 };

    private EditText Field(LinearLayout parent, string label, string value, InputTypes type, string hint)
    {
        parent.AddView(Label(label));
        var edit = new EditText(this) { Text = value, Hint = hint, TextSize = 20, InputType = type };
        parent.AddView(edit);
        return edit;
    }

    private Button Button(string text, Action onClick)
    {
        var button = new Button(this) { Text = text };
        button.Click += (_, _) => onClick();
        return button;
    }

    private void SetDashboards(List<DashboardInfo> dashboards)
    {
        _dashboards = dashboards;
        _dashboard.Adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerDropDownItem,
            dashboards.Select(d => d.UrlPath is null ? d.Title : $"{d.Title}  ({d.UrlPath})").ToList());
        var current = dashboards.FindIndex(d => (d.UrlPath ?? "") == _settings.DashboardPath);
        if (current >= 0) _dashboard.SetSelection(current);
    }

    private async Task TestAsync()
    {
        if (!Uri.TryCreate(_url.Text, UriKind.Absolute, out var uri))
        {
            _status.Text = "That URL doesn't look right.";
            return;
        }

        _status.Text = "Connecting…";
        await using var connection = new HaConnection(HaWebSocketClient.WebSocketUri(uri), _token.Text ?? "");
        try
        {
            await connection.StartAsync();
            await connection.WaitConnectedAsync(TimeSpan.FromSeconds(15));
            SetDashboards((await connection.GetDashboardsAsync()).ToList());
            _status.Text = $"Connected. {connection.States.Count} entities, {_dashboards.Count} dashboards. Pick one and Save.";
        }
        catch (TimeoutException)
        {
            _status.Text = connection.Status.Message;
        }
        catch (Exception ex)
        {
            _status.Text = $"Couldn't connect: {ex.Message}";
        }
    }

    private void Save()
    {
        _settings.BaseUrl = _url.Text ?? "";
        _settings.Token = _token.Text ?? "";
        var selected = _dashboard.SelectedItemPosition;
        if (selected >= 0 && selected < _dashboards.Count) _settings.DashboardPath = _dashboards[selected].UrlPath ?? "";
        _settings.ViewIndex = int.TryParse(_view.Text, out var v) ? v - 1 : 0;
        Finish();
    }
}
