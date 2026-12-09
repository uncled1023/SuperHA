using System.Collections.Concurrent;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Layout;

namespace SuperHA.Render;

/// <summary>Something a card needs beyond entity states, fetched by the host before drawing.</summary>
public abstract record DataNeed;

/// <param name="Calendars">Calendar entity ids.</param>
/// <param name="Days">How many days ahead, from today.</param>
public sealed record CalendarNeed(IReadOnlyList<string> Calendars, int Days) : DataNeed;

/// <param name="Hours">How far back.</param>
/// <param name="WithAttributes">Points carry attributes (thermostats' temperatures and heating).</param>
public sealed record HistoryNeed(IReadOnlyList<string> Entities, double Hours, bool WithAttributes = false) : DataNeed;

/// <param name="Type">daily, hourly or twice_daily.</param>
public sealed record ForecastNeed(string Entity, string Type) : DataNeed;

/// <summary>A still from a camera entity.</summary>
public sealed record CameraNeed(string Entity) : DataNeed;

/// <summary>
/// Data fetched ahead of a render (drawing is synchronous; fetching isn't): calendar events,
/// history and forecasts. Anything missing here hasn't loaded yet; cards show that.
/// </summary>
public sealed class RenderData(
    IReadOnlyDictionary<string, IReadOnlyList<CalendarEvent>> calendars,
    IReadOnlyDictionary<string, IReadOnlyList<HistoryPoint>>? history = null,
    IReadOnlyDictionary<string, IReadOnlyList<ForecastItem>>? forecasts = null,
    IReadOnlyDictionary<string, CameraStill>? cameras = null,
    EnergyState? energy = null)
{
    /// <summary>Today's energy for the energy cards; null if it hasn't loaded yet.</summary>
    public EnergyState? Energy => energy;

    public static readonly RenderData Empty = new(new Dictionary<string, IReadOnlyList<CalendarEvent>>());

    /// <summary>Merged, sorted events of these calendars, or null if any of them isn't loaded.</summary>
    public IReadOnlyList<CalendarEvent>? Events(IEnumerable<string> calendarIds)
    {
        var all = new List<CalendarEvent>();
        foreach (var id in calendarIds)
        {
            if (!calendars.TryGetValue(id, out var events)) return null;
            all.AddRange(events);
        }
        return all.OrderBy(e => e.Start).ThenBy(e => e.Summary, StringComparer.CurrentCulture).ToList();
    }

    public IReadOnlyList<HistoryPoint>? History(string entityId) =>
        history is not null && history.TryGetValue(entityId, out var points) ? points : null;

    public CameraStill? Camera(string entityId) =>
        cameras is not null && cameras.TryGetValue(entityId, out var still) ? still : null;

    public IReadOnlyList<ForecastItem>? Forecast(string entityId, string type) =>
        forecasts is not null && forecasts.TryGetValue(DataCache.ForecastKey(entityId, type), out var items) ? items : null;
}

/// <summary>The energy settings and today's figures (Day is null when no energy is configured).</summary>
public sealed record EnergyState(EnergyPrefs Prefs, EnergyDay? Day, DateTimeOffset Fetched);

/// <summary>A camera snapshot, already greyscale and scaled down, and when it was taken. Null image: the camera gave none.</summary>
public sealed record CameraStill(SKImage? Image, DateTimeOffset Taken);

/// <summary>
/// Fetches and caches what the cards in a view need. Each kind of data has its own lifetime
/// (calendars 10 min, history 5 min, forecasts 30 min) and <see cref="Invalidate"/> drops an
/// entity's data early, e.g. when a calendar starts an event or a weather entity updates.
/// </summary>
public sealed class DataCache
{
    private readonly IDashboardSource source;
    private readonly object _historyGate = new();

    public DataCache(IDashboardSource source)
    {
        this.source = source;
        // Fetched history goes stale the moment it arrives: keep it current with every state change,
        // so a short window (mini-graph hours_to_show: 0.1) is complete between fetches.
        source.States.Changed += id =>
        {
            if (source.States.Get(id) is { } state) AppendLive(state);
        };
    }
    private static readonly TimeSpan CalendarAge = TimeSpan.FromMinutes(10), HistoryAge = TimeSpan.FromMinutes(5),
        ForecastAge = TimeSpan.FromMinutes(30), CameraAge = TimeSpan.FromMinutes(5);

    /// <summary>Snapshots are scaled down to this width: plenty for the Manta, and cheap to keep in memory.</summary>
    private const int CameraMaxWidth = 1200;

    private readonly ConcurrentDictionary<string, (DateTimeOffset Fetched, int Days, IReadOnlyList<CalendarEvent> Events)> _calendars = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Fetched, double Hours, IReadOnlyList<HistoryPoint> Points, bool WithAttributes)> _history = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Fetched, IReadOnlyList<ForecastItem> Items)> _forecasts = new();
    private readonly ConcurrentDictionary<string, CameraStill> _cameras = new();
    private EnergyState? _energy;
    private static readonly TimeSpan EnergyAge = TimeSpan.FromMinutes(5);

    internal static string ForecastKey(string entity, string type) => entity + "|" + type;

    /// <summary>Whether a state change of this entity should drop cached data (calendars, weather).</summary>
    public static bool Affects(string entityId) =>
        entityId.StartsWith("calendar.", StringComparison.Ordinal) || entityId.StartsWith("weather.", StringComparison.Ordinal);

    public void Invalidate(string entityId)
    {
        _calendars.TryRemove(entityId, out _);
        foreach (var key in _forecasts.Keys.Where(k => k.StartsWith(entityId + "|", StringComparison.Ordinal)))
            _forecasts.TryRemove(key, out _);
    }

    public static IEnumerable<DataNeed> NeedsOf(View view) => view.AllCards().SelectMany(c => c.Needs);

    public async Task<RenderData> PrepareAsync(View view, DateTimeOffset now, CancellationToken ct = default)
    {
        var needs = NeedsOf(view).ToList();
        if (needs.Count == 0) return RenderData.Empty;

        await Task.WhenAll(
            LoadCalendarsAsync(needs.OfType<CalendarNeed>().ToList(), now, ct),
            LoadHistoryAsync(needs.OfType<HistoryNeed>().ToList(), now, ct),
            LoadForecastsAsync(needs.OfType<ForecastNeed>().Distinct().ToList(), now, ct),
            LoadCamerasAsync(needs.OfType<CameraNeed>().Select(n => n.Entity).Distinct().ToList(), now, ct),
            needs.OfType<EnergyNeed>().Any() ? LoadEnergyAsync(now, ct) : Task.CompletedTask).ConfigureAwait(false);

        var calendarIds = needs.OfType<CalendarNeed>().SelectMany(n => n.Calendars).Distinct();
        var historyIds = needs.OfType<HistoryNeed>().SelectMany(n => n.Entities).Distinct();
        var forecastKeys = needs.OfType<ForecastNeed>().Select(n => ForecastKey(n.Entity, n.Type)).Distinct();
        return new RenderData(
            calendarIds.Where(_calendars.ContainsKey).ToDictionary(id => id, id => _calendars[id].Events),
            historyIds.Where(_history.ContainsKey).ToDictionary(id => id, id => _history[id].Points),
            forecastKeys.Where(_forecasts.ContainsKey).ToDictionary(k => k, k => _forecasts[k].Items),
            needs.OfType<CameraNeed>().Select(n => n.Entity).Distinct().Where(_cameras.ContainsKey).ToDictionary(e => e, e => _cameras[e]),
            needs.OfType<EnergyNeed>().Any() ? _energy : null);
    }

    private async Task LoadCalendarsAsync(List<CalendarNeed> needs, DateTimeOffset now, CancellationToken ct)
    {
        if (needs.Count == 0) return;
        var days = needs.Max(n => n.Days);
        var stale = needs.SelectMany(n => n.Calendars).Distinct()
            .Where(id => !_calendars.TryGetValue(id, out var c) || now - c.Fetched > CalendarAge || c.Days < days).ToList();
        if (stale.Count == 0) return;
        var start = new DateTimeOffset(now.LocalDateTime.Date, now.Offset);
        await Guard(async () =>
        {
            var events = await source.GetCalendarEventsAsync(stale, start, start.AddDays(days + 1), ct).ConfigureAwait(false);
            foreach (var id in stale) _calendars[id] = (now, days, events.Where(e => e.Calendar == id).ToList());
        }).ConfigureAwait(false);
    }

    private async Task LoadHistoryAsync(List<HistoryNeed> needs, DateTimeOffset now, CancellationToken ct)
    {
        if (needs.Count == 0) return;
        var hours = needs.Max(n => n.Hours);
        var withAttributes = needs.Where(n => n.WithAttributes).SelectMany(n => n.Entities).ToHashSet();
        var stale = needs.SelectMany(n => n.Entities).Distinct()
            .Where(id => !_history.TryGetValue(id, out var h) || now - h.Fetched > HistoryAge || h.Hours < hours
                         || (withAttributes.Contains(id) && !h.WithAttributes))
            .ToList();
        if (stale.Count == 0) return;
        foreach (var group in stale.GroupBy(withAttributes.Contains))
        {
            var ids = group.ToList();
            await Guard(async () =>
            {
                var history = await source.GetHistoryAsync(ids, now.AddHours(-hours), now, group.Key, ct).ConfigureAwait(false);
                lock (_historyGate)
                    foreach (var id in ids) _history[id] = (now, hours, history.TryGetValue(id, out var p) ? p : [], group.Key);
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Adds a live state to an entity's cached history (if it has one), dropping points older than its window.</summary>
    internal void AppendLive(EntityState state)
    {
        lock (_historyGate)
        {
            if (!_history.TryGetValue(state.EntityId, out var cached)) return;
            var time = state.LastUpdated == default ? DateTimeOffset.Now : state.LastUpdated;
            if (cached.Points.Count > 0 && cached.Points[^1].Time >= time) return; // already have it
            var cutoff = time.AddHours(-cached.Hours);
            var points = new List<HistoryPoint>(cached.Points.Count + 1);
            // Keep the last point before the window: it's where the line enters it.
            var firstInWindow = cached.Points.ToList().FindIndex(p => p.Time >= cutoff);
            var from = firstInWindow <= 0 ? 0 : firstInWindow - 1;
            for (var i = from; i < cached.Points.Count; i++) points.Add(cached.Points[i]);
            points.Add(new HistoryPoint(time, state.State, cached.WithAttributes ? state.Attributes : null));
            _history[state.EntityId] = cached with { Points = points };
        }
    }

    private async Task LoadForecastsAsync(List<ForecastNeed> needs, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var need in needs)
        {
            var key = ForecastKey(need.Entity, need.Type);
            if (_forecasts.TryGetValue(key, out var f) && now - f.Fetched <= ForecastAge) continue;
            await Guard(async () =>
                _forecasts[key] = (now, await source.GetForecastAsync(need.Entity, need.Type, ct).ConfigureAwait(false))).ConfigureAwait(false);
        }
    }

    /// <summary>Today's energy: settings, hourly statistics since midnight, and 5-minute ones for the hour under way.</summary>
    private async Task LoadEnergyAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (_energy is { } cached && now - cached.Fetched <= EnergyAge && cached.Day?.Date == now.LocalDateTime.Date) return;
        await Guard(async () =>
        {
            var prefs = EnergyPrefs.Parse(await source.GetEnergyPrefsAsync(ct).ConfigureAwait(false));
            if (prefs.IsEmpty)
            {
                _energy = new EnergyState(prefs, null, now);
                return;
            }
            var ids = prefs.AllStatistics.ToList();
            var midnight = new DateTimeOffset(now.LocalDateTime.Date, now.Offset);
            var hourStart = new DateTimeOffset(now.LocalDateTime.Date.AddHours(now.LocalDateTime.Hour), now.Offset);
            var hourly = await source.GetStatisticsAsync(ids, midnight, now, "hour", ct).ConfigureAwait(false);
            var recent = await source.GetStatisticsAsync(ids, hourStart.AddHours(-1), now, "5minute", ct).ConfigureAwait(false);
            _energy = new EnergyState(prefs, EnergyDay.Build(prefs, now.LocalDateTime.Date, hourly, recent), now);
        }).ConfigureAwait(false);
    }

    private async Task LoadCamerasAsync(List<string> cameras, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var camera in cameras)
        {
            if (_cameras.TryGetValue(camera, out var still) && now - still.Taken <= CameraAge) continue;
            try
            {
                var bytes = await source.GetCameraImageAsync(camera, ct).ConfigureAwait(false);
                _cameras[camera] = new CameraStill(bytes is null ? null : ToGreyscale(bytes), now);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or NotSupportedException)
            {
                // Keep the last still; a camera never loaded shows as loading.
            }
        }
    }

    /// <summary>Decodes, scales down and converts to 8-bit grey, the way the panel will show it anyway.</summary>
    private static SKImage? ToGreyscale(byte[] bytes)
    {
        using var decoded = SKBitmap.Decode(bytes);
        if (decoded is null) return null;
        var scale = Math.Min(1f, (float)CameraMaxWidth / decoded.Width);
        var info = new SKImageInfo(Math.Max(1, (int)(decoded.Width * scale)), Math.Max(1, (int)(decoded.Height * scale)), SKColorType.Gray8, SKAlphaType.Opaque);
        using var grey = new SKBitmap(info);
        using (var canvas = new SKCanvas(grey))
        using (var paint = new SKPaint { IsAntialias = true })
        using (var original = SKImage.FromBitmap(decoded))
        {
            canvas.DrawImage(original, info.Rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
        return SKImage.FromBitmap(grey);
    }

    /// <summary>A failed fetch keeps whatever was cached; something never loaded shows as loading.</summary>
    private static async Task Guard(Func<Task> fetch)
    {
        try { await fetch().ConfigureAwait(false); }
        catch (Exception ex) when (ex is HaProtocolException or InvalidOperationException or NotSupportedException) { }
    }
}
