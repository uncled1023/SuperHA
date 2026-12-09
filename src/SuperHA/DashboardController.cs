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
    private JsonElement _config;
    private HashSet<string> _visibleEntities = [];
    private DataCache? _cache;
    private RenderData _data = RenderData.Empty;
    private CancellationTokenSource? _life;

    /// <summary>The gear in the header was tapped; the host opens Settings its own way (activity or screensaver).</summary>
    public event Action? SettingsRequested;

    public DashboardController(Context context, BoardView board)
    {
        _settings = new AppSettings(context);
        _board = board;
        _board.Tapped += OnTapped;
        _redraw = new ChangeThrottle(RedrawInterval, () => _board.Post(() => _ = RefreshAndRedrawAsync()));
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
        _cache = new DataCache(source);
        source.States.Changed += id =>
        {
            // Calendars change state as events start and end, weather entities as forecasts update: re-read then.
            if (DataCache.Affects(id)) _cache.Invalidate(id);
            if (_visibleEntities.Contains(id)) _redraw.Signal();
        };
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
            _config = config;
            _dashboard = Dashboard.Parse(config);
            _visibleEntities = VisibleEntities(config, _settings.ViewIndex);
            await RefreshAndRedrawAsync();
        }
        catch (Exception ex)
        {
            _board.ShowMessage("Can't show this dashboard", ex.Message);
        }
    }

    /// <summary>Entities the current view's config mentions, until the first refresh adds what cards find themselves (<see cref="View.WatchedEntities"/>).</summary>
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

    /// <summary>Fetches what the view needs beyond states (calendars, history, forecasts; cached, so usually free), then redraws.</summary>
    private async Task RefreshAndRedrawAsync()
    {
        if (_dashboard is { Views.Count: > 0 } dashboard && _cache is { } cache)
        {
            var view = dashboard.Views[Math.Clamp(_settings.ViewIndex, 0, dashboard.Views.Count - 1)];
            try { _data = await cache.PrepareAsync(view, DateTimeOffset.Now); }
            catch (Exception) { /* keep the last data */ }
            // Now that the area registry and such are loaded, cards can say which entities they draw.
            _visibleEntities = view.WatchedEntities(_data);
        }
        Redraw();
    }

    private void Redraw(string? notice)
    {
        if (_dashboard is null || _source is not { } source) return;
        _board.ShowDashboard(_dashboard, _settings.ViewIndex, source.States.Get, notice ?? (source.Status.Connected ? null : "Offline"), _data);
    }

    /// <summary>Redraws on each new minute, for the clock in the header.</summary>
    private async Task TickClockAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.Now;
            try { await Task.Delay(TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond), ct); }
            catch (OperationCanceledException) { return; }
            _board.Post(() => _ = RefreshAndRedrawAsync());
        }
    }

    /// <summary>A tab in the header: show that view from now on (also in the screensaver), on its first page.</summary>
    private void ShowView(int index)
    {
        if (_dashboard is not { Views.Count: > 0 } dashboard) return;
        _settings.ViewIndex = Math.Clamp(index, 0, dashboard.Views.Count - 1);
        _visibleEntities = VisibleEntities(_config, _settings.ViewIndex);
        _ = RefreshAndRedrawAsync();
    }

    private async void OnTapped(object? sender, HitRegion hit)
    {
        switch (hit.Action)
        {
            case TapAction.ShowView: ShowView(hit.Target); return;
            case TapAction.Settings: SettingsRequested?.Invoke(); return;
        }
        if (_source is not { } source) return;
        try
        {
            if (hit.Action == TapAction.Toggle) await source.CallServiceAsync("homeassistant", "toggle", hit.EntityId);
            else if (hit is { Action: TapAction.Service, Call: { } call }) await source.CallServiceAsync(call.Domain, call.Service, call.EntityId, call.Data);
            // The resulting state_changed event triggers the redraw.
        }
        catch (Exception ex)
        {
            Redraw($"That didn't work: {ex.Message}"); // shown in the header until the next redraw
        }
    }

    public void Dispose()
    {
        _board.Tapped -= OnTapped;
        Stop();
        _redraw.Dispose();
    }
}
