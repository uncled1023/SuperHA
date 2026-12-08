using Android.Text;
using Android.Views;
using Android.Widget;
using SuperHA.Core.Dashboard;
using SuperHA.Core.HomeAssistant;

namespace SuperHA;

/// <summary>
/// Plain settings form, built in code. A first cut: later this could pick entities from a list
/// fetched from HA, or take the token from a phone via QR code the way SuperBoard adds calendars.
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
    private EditText _url = null!, _token = null!, _title = null!, _refresh = null!, _entities = null!;
    private TextView _status = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _settings = new AppSettings(this);
        var dashboard = _settings.Dashboard;

        var form = new LinearLayout(this) { Orientation = Orientation.Vertical };
        form.SetPadding(48, 48, 48, 48);

        _url = Field(form, "Home Assistant URL", _settings.BaseUrl, InputTypes.ClassText | InputTypes.TextVariationUri, "http://homeassistant.local:8123");
        _token = Field(form, "Long-lived access token", _settings.Token, InputTypes.ClassText | InputTypes.TextVariationPassword, "From your HA profile → Security");
        _title = Field(form, "Board title", dashboard.Title, InputTypes.ClassText, "Home");
        _refresh = Field(form, "Refresh every (seconds)", dashboard.RefreshSeconds.ToString(), InputTypes.ClassNumber, "60");
        _entities = Field(form, "Entities, one per line", string.Join('\n', dashboard.Tiles.Select(t => t.EntityId)),
            InputTypes.ClassText | InputTypes.TextFlagMultiLine, "sensor.living_room_temperature\nlight.kitchen");
        _entities.SetMinLines(6);

        var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        buttons.AddView(Button("Test connection", () => _ = TestAsync()));
        buttons.AddView(Button("Save", Save));
        buttons.AddView(Button("Cancel", Finish));
        form.AddView(buttons);

        _status = new TextView(this) { TextSize = 18 };
        form.AddView(_status);

        var scroll = new ScrollView(this);
        scroll.AddView(form);
        SetContentView(scroll);
    }

    private EditText Field(LinearLayout parent, string label, string value, InputTypes type, string hint)
    {
        parent.AddView(new TextView(this) { Text = label, TextSize = 18 });
        var edit = new EditText(this) { Text = value, Hint = hint, TextSize = 20 };
        edit.InputType = type;
        parent.AddView(edit);
        return edit;
    }

    private Button Button(string text, Action onClick)
    {
        var button = new Button(this) { Text = text };
        button.Click += (_, _) => onClick();
        return button;
    }

    private async Task TestAsync()
    {
        if (!Uri.TryCreate(_url.Text, UriKind.Absolute, out var uri))
        {
            _status.Text = "That URL doesn't look right.";
            return;
        }

        _status.Text = "Connecting…";
        try
        {
            using var client = new HaClient(uri, _token.Text ?? "");
            _status.Text = await client.PingAsync() ? "Connected." : "Home Assistant refused the token.";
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
        _settings.Dashboard = new DashboardConfig
        {
            Title = string.IsNullOrWhiteSpace(_title.Text) ? "Home" : _title.Text.Trim(),
            RefreshSeconds = int.TryParse(_refresh.Text, out var s) ? Math.Clamp(s, 10, 3600) : 60,
            Tiles = DashboardConfig.ParseEntityList(_entities.Text ?? ""),
        };
        Finish();
    }
}
