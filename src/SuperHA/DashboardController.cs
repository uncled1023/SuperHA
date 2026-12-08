using Android.Content;
using SuperHA.Core.Dashboard;
using SuperHA.Core.HomeAssistant;

namespace SuperHA;

/// <summary>
/// Polls Home Assistant on a timer and pushes results into a <see cref="BoardView"/>.
/// Shared by the full-screen activity and the screensaver so both behave the same.
/// </summary>
internal sealed class DashboardController : IDisposable
{
    private readonly AppSettings _settings;
    private readonly BoardView _board;
    private CancellationTokenSource? _loop;
    private HaClient? _client;

    public DashboardController(Context context, BoardView board)
    {
        _settings = new AppSettings(context);
        _board = board;
        _board.TileTapped += OnTileTapped;
    }

    /// <summary>Starts (or restarts, picking up new settings) the refresh loop. Call on the UI thread.</summary>
    public void Start()
    {
        Stop();
        var config = _settings.Dashboard;
        _board.Title = config.Title;

        if (!_settings.IsConfigured)
        {
            _board.ShowMessage("Not set up yet.\nLong-press anywhere to open Settings.");
            return;
        }

        _client = new HaClient(new Uri(_settings.BaseUrl), _settings.Token);
        _loop = new CancellationTokenSource();
        _ = RunAsync(config, _client, _loop.Token);
    }

    public void Stop()
    {
        _loop?.Cancel();
        _loop?.Dispose();
        _loop = null;
        _client?.Dispose();
        _client = null;
    }

    private async Task RunAsync(DashboardConfig config, HaClient client, CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(10, config.RefreshSeconds));
        while (!ct.IsCancellationRequested)
        {
            await RefreshAsync(config, client, ct);
            try { await Task.Delay(interval, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task RefreshAsync(DashboardConfig config, HaClient client, CancellationToken ct)
    {
        try
        {
            var states = await client.GetStatesAsync(config.Tiles.Select(t => t.EntityId), ct);
            // Awaits resume on the UI thread (Android's main-looper SynchronizationContext).
            _board.ShowStates(states, config.Tiles, DateTimeOffset.Now);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Keep the last good states on screen and just flag the failure.
            _board.ShowError(ex.Message);
        }
    }

    private async void OnTileTapped(object? sender, EntityState state)
    {
        if (_client is not { } client || _loop is not { } loop || !TileFormatter.IsToggleable(state)) return;
        try
        {
            await client.ToggleAsync(state.EntityId, loop.Token);
            await RefreshAsync(_settings.Dashboard, client, loop.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _board.ShowError(ex.Message);
        }
    }

    public void Dispose()
    {
        _board.TileTapped -= OnTileTapped;
        Stop();
    }
}
