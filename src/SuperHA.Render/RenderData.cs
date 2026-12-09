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

/// <summary>Long-term statistics of these entities, per <paramref name="Period"/>, over the last <paramref name="Days"/>.</summary>
public sealed record StatisticsNeed(IReadOnlyList<string> Statistics, string Period, double Days, IReadOnlyList<string> Types) : DataNeed
{
    internal string Key(string statistic) => $"{statistic}|{Period}|{Days}|{string.Join(",", Types)}";
}

/// <summary>One statistic over a period, as the statistic card asks for it (<paramref name="PeriodJson"/> is its <c>period</c>).</summary>
public sealed record StatisticValueNeed(string Statistic, string PeriodJson, string Type) : DataNeed
{
    internal string Key => $"{Statistic}|{PeriodJson}|{Type}";
}

public sealed record TodoNeed(string Entity) : DataNeed;

/// <param name="Hours">How far back.</param>
public sealed record LogbookNeed(IReadOnlyList<string> Entities, double Hours) : DataNeed;

/// <summary>The area registry (area cards).</summary>
public sealed record AreaNeed : DataNeed
{
    public static readonly AreaNeed Instance = new();
}

/// <summary>An entity picture, such as a media player's artwork.</summary>
public sealed record ImageNeed(string Url) : DataNeed;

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

    internal IReadOnlyDictionary<string, IReadOnlyList<StatisticRow>> StatisticRows { get; init; } = new Dictionary<string, IReadOnlyList<StatisticRow>>();
    internal IReadOnlyDictionary<string, StatisticValue?> StatisticValues { get; init; } = new Dictionary<string, StatisticValue?>();
    internal IReadOnlyDictionary<string, IReadOnlyList<TodoItem>> TodoItems { get; init; } = new Dictionary<string, IReadOnlyList<TodoItem>>();
    internal IReadOnlyDictionary<string, IReadOnlyList<LogbookEntry>> LogbookEntries { get; init; } = new Dictionary<string, IReadOnlyList<LogbookEntry>>();
    internal IReadOnlyDictionary<string, CameraStill> Images { get; init; } = new Dictionary<string, CameraStill>();

    /// <summary>The area registry; null if it hasn't loaded yet.</summary>
    public AreaRegistry? Areas { get; init; }

    /// <summary>One entity's statistics for a need, or null if not loaded.</summary>
    public IReadOnlyList<StatisticRow>? Statistics(StatisticsNeed need, string statistic) =>
        StatisticRows.TryGetValue(need.Key(statistic), out var rows) ? rows : null;

    /// <summary>Whether the value has loaded (it may still be null: no statistics for that period).</summary>
    public bool TryStatistic(StatisticValueNeed need, out StatisticValue? value) => StatisticValues.TryGetValue(need.Key, out value);

    public IReadOnlyList<TodoItem>? Todo(string entity) => TodoItems.TryGetValue(entity, out var items) ? items : null;

    /// <summary>Merged entries of these entities, newest first, or null if any isn't loaded.</summary>
    public IReadOnlyList<LogbookEntry>? Logbook(IEnumerable<string> entities)
    {
        var all = new List<LogbookEntry>();
        foreach (var id in entities)
        {
            if (!LogbookEntries.TryGetValue(id, out var entries)) return null;
            all.AddRange(entries);
        }
        return all.OrderByDescending(e => e.When).ToList();
    }

    public CameraStill? Image(string url) => Images.TryGetValue(url, out var still) ? still : null;
}

/// <summary>The energy settings and today's figures (Day is null when no energy is configured).</summary>
public sealed record EnergyState(EnergyPrefs Prefs, EnergyDay? Day, DateTimeOffset Fetched)
{
    /// <summary>Cost statistic of each priced energy statistic (grid, return, gas, water).</summary>
    public IReadOnlyDictionary<string, string> Costs { get; init; } = new Dictionary<string, string>();

    /// <summary>HA's currency code (USD, EUR...), if known.</summary>
    public string? Currency { get; init; }

    /// <summary>Grid energy from fossil fuels each hour (CO2 Signal); null without it.</summary>
    public double[]? FossilHours { get; init; }

    /// <summary>Forecast solar production each hour, kWh; null without a forecast integration.</summary>
    public double[]? SolarForecast { get; init; }

    /// <summary>Today's cost of one energy statistic, or null if it isn't priced.</summary>
    public double? CostOf(string statistic) =>
        Day is not null && Costs.TryGetValue(statistic, out var cost) ? Day.TotalOf(cost) : null;
}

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
            if (source.States.Get(id) is { } state)
            {
                AppendLive(state);
                AppendLogbook(state);
            }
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
    private readonly ConcurrentDictionary<string, (DateTimeOffset Fetched, IReadOnlyList<StatisticRow> Rows)> _statistics = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Fetched, StatisticValue? Value)> _statisticValues = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Fetched, IReadOnlyList<TodoItem> Items)> _todos = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Fetched, double Hours, IReadOnlyList<LogbookEntry> Entries)> _logbook = new();
    private readonly ConcurrentDictionary<string, CameraStill> _images = new();
    private (DateTimeOffset Fetched, AreaRegistry Areas)? _areas;
    private static readonly TimeSpan StatisticsAge = TimeSpan.FromMinutes(10), TodoAge = TimeSpan.FromMinutes(10),
        LogbookAge = TimeSpan.FromMinutes(5), AreaAge = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan EnergyAge = TimeSpan.FromMinutes(5);

    internal static string ForecastKey(string entity, string type) => entity + "|" + type;

    /// <summary>Whether a state change of this entity should drop cached data (calendars, weather).</summary>
    public static bool Affects(string entityId) =>
        entityId.StartsWith("calendar.", StringComparison.Ordinal) || entityId.StartsWith("weather.", StringComparison.Ordinal)
        || entityId.StartsWith("todo.", StringComparison.Ordinal);

    public void Invalidate(string entityId)
    {
        _calendars.TryRemove(entityId, out _);
        _todos.TryRemove(entityId, out _);
        foreach (var key in _forecasts.Keys.Where(k => k.StartsWith(entityId + "|", StringComparison.Ordinal)))
            _forecasts.TryRemove(key, out _);
    }

    public static IEnumerable<DataNeed> NeedsOf(View view) => view.AllCards().SelectMany(c => c.Needs);

    private IEnumerable<DataNeed> LiveNeedsOf(View view) => view.AllCards().SelectMany(c => c.NeedsFor(source.States.Get));

    public async Task<RenderData> PrepareAsync(View view, DateTimeOffset now, CancellationToken ct = default)
    {
        var needs = LiveNeedsOf(view).ToList();
        if (needs.Count == 0) return RenderData.Empty;

        await Task.WhenAll(
            LoadCalendarsAsync(needs.OfType<CalendarNeed>().ToList(), now, ct),
            LoadHistoryAsync(needs.OfType<HistoryNeed>().ToList(), now, ct),
            LoadForecastsAsync(needs.OfType<ForecastNeed>().Distinct().ToList(), now, ct),
            LoadCamerasAsync(needs.OfType<CameraNeed>().Select(n => n.Entity).Distinct().ToList(), now, ct),
            needs.OfType<EnergyNeed>().Any() ? LoadEnergyAsync(now, ct) : Task.CompletedTask,
            LoadStatisticsAsync(needs.OfType<StatisticsNeed>().Distinct().ToList(), now, ct),
            LoadStatisticValuesAsync(needs.OfType<StatisticValueNeed>().Distinct().ToList(), now, ct),
            LoadTodosAsync(needs.OfType<TodoNeed>().Select(n => n.Entity).Distinct().ToList(), now, ct),
            LoadLogbookAsync(needs.OfType<LogbookNeed>().ToList(), now, ct),
            needs.OfType<AreaNeed>().Any() ? LoadAreasAsync(now, ct) : Task.CompletedTask,
            LoadImagesAsync(needs.OfType<ImageNeed>().Select(n => n.Url).Distinct().ToList(), ct)).ConfigureAwait(false);

        var calendarIds = needs.OfType<CalendarNeed>().SelectMany(n => n.Calendars).Distinct();
        var historyIds = needs.OfType<HistoryNeed>().SelectMany(n => n.Entities).Distinct();
        var forecastKeys = needs.OfType<ForecastNeed>().Select(n => ForecastKey(n.Entity, n.Type)).Distinct();
        return new RenderData(
            calendarIds.Where(_calendars.ContainsKey).ToDictionary(id => id, id => _calendars[id].Events),
            historyIds.Where(_history.ContainsKey).ToDictionary(id => id, id => _history[id].Points),
            forecastKeys.Where(_forecasts.ContainsKey).ToDictionary(k => k, k => _forecasts[k].Items),
            needs.OfType<CameraNeed>().Select(n => n.Entity).Distinct().Where(_cameras.ContainsKey).ToDictionary(e => e, e => _cameras[e]),
            needs.OfType<EnergyNeed>().Any() ? _energy : null)
        {
            StatisticRows = needs.OfType<StatisticsNeed>().SelectMany(n => n.Statistics.Select(n.Key)).Distinct()
                .Where(_statistics.ContainsKey).ToDictionary(k => k, k => _statistics[k].Rows),
            StatisticValues = needs.OfType<StatisticValueNeed>().Select(n => n.Key).Distinct()
                .Where(_statisticValues.ContainsKey).ToDictionary(k => k, k => _statisticValues[k].Value),
            TodoItems = needs.OfType<TodoNeed>().Select(n => n.Entity).Distinct().Where(_todos.ContainsKey).ToDictionary(e => e, e => _todos[e].Items),
            LogbookEntries = needs.OfType<LogbookNeed>().SelectMany(n => n.Entities.Select(e => (e, n.Hours))).GroupBy(x => x.e)
                .Where(g => _logbook.ContainsKey(g.Key))
                .ToDictionary(g => g.Key, g => (IReadOnlyList<LogbookEntry>)_logbook[g.Key].Entries.Where(x => x.When >= now.AddHours(-g.Max(y => y.Hours))).ToList()),
            Areas = needs.OfType<AreaNeed>().Any() ? _areas?.Areas : null,
            Images = needs.OfType<ImageNeed>().Select(n => n.Url).Distinct().Where(_images.ContainsKey).ToDictionary(u => u, u => _images[u]),
        };
    }

    private async Task LoadStatisticsAsync(List<StatisticsNeed> needs, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var need in needs)
        {
            var stale = need.Statistics.Where(id => !_statistics.TryGetValue(need.Key(id), out var c) || now - c.Fetched > StatisticsAge).ToList();
            if (stale.Count == 0) continue;
            await Guard(async () =>
            {
                var rows = await source.GetStatisticRowsAsync(stale, now.AddDays(-need.Days), now, need.Period, need.Types, ct).ConfigureAwait(false);
                foreach (var id in stale) _statistics[need.Key(id)] = (now, rows.TryGetValue(id, out var r) ? r : []);
            }).ConfigureAwait(false);
        }
    }

    private async Task LoadStatisticValuesAsync(List<StatisticValueNeed> needs, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var need in needs)
        {
            if (_statisticValues.TryGetValue(need.Key, out var c) && now - c.Fetched <= StatisticsAge) continue;
            await Guard(async () =>
            {
                var period = System.Text.Json.Nodes.JsonNode.Parse(need.PeriodJson) as System.Text.Json.Nodes.JsonObject ?? [];
                _statisticValues[need.Key] = (now, await source.GetStatisticValueAsync(need.Statistic, period, need.Type, ct).ConfigureAwait(false));
            }).ConfigureAwait(false);
        }
    }

    private async Task LoadTodosAsync(List<string> lists, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var list in lists)
        {
            if (_todos.TryGetValue(list, out var c) && now - c.Fetched <= TodoAge) continue;
            await Guard(async () => _todos[list] = (now, await source.GetTodoItemsAsync(list, ct).ConfigureAwait(false))).ConfigureAwait(false);
        }
    }

    private async Task LoadLogbookAsync(List<LogbookNeed> needs, DateTimeOffset now, CancellationToken ct)
    {
        if (needs.Count == 0) return;
        var hours = needs.Max(n => n.Hours);
        var stale = needs.SelectMany(n => n.Entities).Distinct()
            .Where(id => !_logbook.TryGetValue(id, out var c) || now - c.Fetched > LogbookAge || c.Hours < hours).ToList();
        if (stale.Count == 0) return;
        await Guard(async () =>
        {
            var entries = await source.GetLogbookAsync(stale, now.AddHours(-hours), now, ct).ConfigureAwait(false);
            lock (_historyGate)
                foreach (var id in stale) _logbook[id] = (now, hours, entries.Where(e => e.EntityId == id).ToList());
        }).ConfigureAwait(false);
    }

    /// <summary>A state change goes straight into the logbook of an entity that has one, so it's current between fetches.</summary>
    internal void AppendLogbook(EntityState state)
    {
        lock (_historyGate)
        {
            if (!_logbook.TryGetValue(state.EntityId, out var cached)) return;
            if (cached.Entries.Count > 0 && cached.Entries[0].State == state.State) return; // an attribute change
            var when = state.LastChanged == default ? DateTimeOffset.Now : state.LastChanged;
            var entries = new List<LogbookEntry>(cached.Entries.Count + 1) { new(when, state.EntityId, state.FriendlyName, state.State, null) };
            entries.AddRange(cached.Entries);
            _logbook[state.EntityId] = cached with { Entries = entries };
        }
    }

    private async Task LoadAreasAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (_areas is { } c && now - c.Fetched <= AreaAge) return;
        await Guard(async () => _areas = (now, await source.GetAreasAsync(ct).ConfigureAwait(false))).ConfigureAwait(false);
    }

    /// <summary>Pictures are keyed by URL (a new track has a new one), so only the ones still in use are kept.</summary>
    private async Task LoadImagesAsync(List<string> urls, CancellationToken ct)
    {
        foreach (var old in _images.Keys.Except(urls).ToList()) _images.TryRemove(old, out _);
        foreach (var url in urls)
        {
            if (_images.ContainsKey(url)) continue;
            try
            {
                var bytes = await source.GetImageAsync(url, ct).ConfigureAwait(false);
                _images[url] = new CameraStill(bytes is null ? null : ToGreyscale(bytes), DateTimeOffset.Now);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or NotSupportedException)
            {
            }
        }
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
            // Costs: set in the settings, or made by HA from a price (energy/info).
            var costs = prefs.CostStats;
            await Guard(async () => costs = prefs.ResolveCosts(await source.GetEnergyInfoAsync(ct).ConfigureAwait(false))).ConfigureAwait(false);
            var ids = prefs.AllStatistics.Concat(costs.Values).Distinct().ToList();
            var midnight = new DateTimeOffset(now.LocalDateTime.Date, now.Offset);
            var hourStart = new DateTimeOffset(now.LocalDateTime.Date.AddHours(now.LocalDateTime.Hour), now.Offset);
            var hourly = await source.GetStatisticsAsync(ids, midnight, now, "hour", ct).ConfigureAwait(false);
            var recent = await source.GetStatisticsAsync(ids, hourStart.AddHours(-1), now, "5minute", ct).ConfigureAwait(false);
            var day = EnergyDay.Build(prefs, now.LocalDateTime.Date, hourly, recent);

            // The extras are optional: any of them failing leaves the rest of the energy cards working.
            if (_currency is null) await Guard(async () => _currency = await source.GetCurrencyAsync(ct).ConfigureAwait(false) ?? "").ConfigureAwait(false);
            if (_co2Entity is null) await Guard(async () => _co2Entity = await source.GetCo2SignalEntityAsync(ct).ConfigureAwait(false) ?? "").ConfigureAwait(false);
            double[]? fossil = null;
            if (_co2Entity is { Length: > 0 } co2 && prefs.GridIn.Count > 0)
                await Guard(async () =>
                {
                    var byHour = await source.GetFossilEnergyAsync(prefs.GridIn, co2, midnight, now, "hour", ct).ConfigureAwait(false);
                    fossil = new double[24];
                    foreach (var (start, kwh) in byHour)
                        if (start.LocalDateTime.Date == now.LocalDateTime.Date) fossil[start.LocalDateTime.Hour] += kwh;
                }).ConfigureAwait(false);
            double[]? forecast = null;
            if (prefs.SolarForecasts.Count > 0)
                await Guard(async () => forecast = SolarForecastHours(await source.GetSolarForecastAsync(ct).ConfigureAwait(false), prefs.SolarForecasts,
                    now.LocalDateTime.Date)).ConfigureAwait(false);

            _energy = new EnergyState(prefs, day, now)
            {
                Costs = costs, Currency = _currency is { Length: > 0 } c ? c : null, FossilHours = fossil, SolarForecast = forecast,
            };
        }).ConfigureAwait(false);
    }

    private string? _currency, _co2Entity;

    /// <summary>
    /// Today's forecast per hour in kWh, summed over the solar forecast entries:
    /// <c>{"entry_id": {"wh_hours": {"2026-12-08T10:00:00+00:00": 1200}}}</c>.
    /// </summary>
    public static double[]? SolarForecastHours(System.Text.Json.JsonElement result, IEnumerable<string> entries, DateTime date)
    {
        var hours = new double[24];
        var any = false;
        foreach (var entry in entries)
        {
            var wh = result.Obj(entry).Obj("wh_hours");
            if (wh.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
            foreach (var p in wh.EnumerateObject())
            {
                if (p.Value.ValueKind != System.Text.Json.JsonValueKind.Number
                    || !DateTimeOffset.TryParse(p.Name, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)
                    || t.LocalDateTime.Date != date) continue;
                hours[t.LocalDateTime.Hour] += p.Value.GetDouble() / 1000;
                any = true;
            }
        }
        return any ? hours : null;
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
