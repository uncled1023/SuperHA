using System.Text.Json;
using Android.Content;
using SuperHA.Core;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render;
using SuperHA.Render.Layout;

namespace SuperHA;

/// <summary>
/// Keeps a live WebSocket link to Home Assistant and redraws the board when something on it
/// changes. Shared by the full-screen activity and the screensaver so both behave the same.
/// </summary>
internal sealed class DashboardController : IDisposable
{
    /// <summary>E-ink redraws are visible, so changes are batched: at most one redraw per this interval.</summary>
    private static readonly TimeSpan RedrawInterval = TimeSpan.FromSeconds(5);

    private readonly AppSettings _settings;
    private readonly BoardView _board;
    private readonly ChangeThrottle _redraw;
    private HaConnection? _source;
    private Dashboard? _dashboard;
    private HashSet<string> _visibleEntities = [];
    private CancellationTokenSource? _life;

    public DashboardController(Context context, BoardView board)
    {
        _settings = new AppSettings(context);
        _board = board;
        _board.Tapped += OnTapped;
        _redraw = new ChangeThrottle(RedrawInterval, () => _board.Post(Redraw));
    }

    /// <summary>Connects (picking up any new settings) and starts drawing. Call on the UI thread.</summary>
    public void Start()
    {
        Stop();
        if (!_settings.IsConfigured)
        {
            _board.ShowMessage("Not set up yet", "Long-press anywhere to open Settings and connect to Home Assistant.");
            return;
        }

        _life = new CancellationTokenSource();
        var source = new HaConnection(HaWebSocketClient.WebSocketUri(new Uri(_settings.BaseUrl)), _settings.Token);
        source.States.Changed += id => { if (_visibleEntities.Contains(id)) _redraw.Signal(); };
        source.States.Reset += () => _board.Post(() => _ = LoadDashboardAsync());
        source.StatusChanged += () => _board.Post(OnStatusChanged);
        source.DashboardChanged += path => { if ((path ?? "") == _settings.DashboardPath) _board.Post(() => _ = LoadDashboardAsync()); };
        _source = source;
        _board.ShowMessage("SuperHA", "Connecting to Home Assistant…");
        _ = source.StartAsync();
        _ = TickClockAsync(_life.Token);
    }

    public void Stop()
    {
        _life?.Cancel();
        _life?.Dispose();
        _life = null;
        if (_source is { } s) _ = s.DisposeAsync().AsTask();
        _source = null;
    }

    private async Task LoadDashboardAsync()
    {
        if (_source is not { } source) return;
        var path = _settings.DashboardPath;
        try
        {
            var config = await source.GetDashboardConfigAsync(path.Length == 0 ? null : path);
            _dashboard = Dashboard.Parse(config);
            _visibleEntities = VisibleEntities(config, _settings.ViewIndex);
            Redraw();
        }
        catch (Exception ex)
        {
            _board.ShowMessage("Can't show this dashboard", ex.Message);
        }
    }

    /// <summary>Entities the current view mentions; changes to anything else don't cost a redraw.</summary>
    private static HashSet<string> VisibleEntities(JsonElement config, int viewIndex)
    {
        var views = config.Arr("views").ToList();
        return views.Count == 0 ? [] : views[Math.Clamp(viewIndex, 0, views.Count - 1)].FindEntityIds().ToHashSet();
    }

    private void OnStatusChanged()
    {
        if (_source is not { } source) return;
        if (_dashboard is null && !source.Status.Connected) _board.ShowMessage("Waiting for Home Assistant", source.Status.Message);
        else Redraw(); // header shows "Offline" while the link is down
    }

    private void Redraw() => Redraw(null);

    private void Redraw(string? notice)
    {
        if (_dashboard is null || _source is not { } source) return;
        _board.ShowDashboard(_dashboard, _settings.ViewIndex, source.States.Get, notice ?? (source.Status.Connected ? null : "Offline"));
    }

    /// <summary>Redraws on each new minute, for the clock in the header.</summary>
    private async Task TickClockAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.Now;
            try { await Task.Delay(TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond), ct); }
            catch (OperationCanceledException) { return; }
            _board.Post(Redraw);
        }
    }

    private async void OnTapped(object? sender, HitRegion hit)
    {
        if (_source is not { } source || hit.Action != TapAction.Toggle) return;
        try
        {
            await source.CallServiceAsync("homeassistant", "toggle", hit.EntityId);
            // The resulting state_changed event triggers the redraw.
        }
        catch (Exception ex)
        {
            Redraw($"Couldn't toggle: {ex.Message}"); // shown in the header until the next redraw
        }
    }

    public void Dispose()
    {
        _board.Tapped -= OnTapped;
        Stop();
        _redraw.Dispose();
    }
}
