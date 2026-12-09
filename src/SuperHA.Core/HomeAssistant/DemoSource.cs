using System.Globalization;
using System.Text.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// Serves a dashboard and states from JSON files instead of a live HA, for development,
/// tests and trying the renderer without a token. A folder holds <c>states.json</c>
/// (a <c>get_states</c> result) and one or more <c>dashboard-*.json</c> Lovelace configs;
/// <c>dashboard-default.json</c> is the default dashboard.
/// </summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(double))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class DemoJson : System.Text.Json.Serialization.JsonSerializerContext;

public sealed class DemoSource(string folder) : IDashboardSource
{
    public StateStore States { get; } = new();

    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Starting;

    public event Action<string?>? DashboardChanged { add { } remove { } }
    public event Action? StatusChanged;

    public async Task StartAsync(CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(Path.Combine(folder, "states.json"));
        States.ReplaceAll(await JsonSerializer.DeserializeAsync(stream, HaJsonContext.Default.ListEntityState, ct) ?? []);
        Status = new ConnectionStatus(true, $"Demo data from {Path.GetFileName(Path.GetFullPath(folder))}");
        StatusChanged?.Invoke();
    }

    public Task<IReadOnlyList<DashboardInfo>> GetDashboardsAsync(CancellationToken ct = default)
    {
        IReadOnlyList<DashboardInfo> list = Directory.GetFiles(folder, "dashboard-*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f)["dashboard-".Length..])
            .OrderBy(n => n == "default" ? "" : n, StringComparer.Ordinal)
            .Select(n => n == "default" ? new DashboardInfo(null, "Overview (default)") : new DashboardInfo(n, StateFormatter.Titleize(n)))
            .ToList();
        return Task.FromResult(list);
    }

    public async Task<JsonElement> GetDashboardConfigAsync(string? urlPath, CancellationToken ct = default)
    {
        var path = Path.Combine(folder, $"dashboard-{urlPath ?? "default"}.json");
        if (!File.Exists(path)) throw new DashboardNotFoundException(urlPath);
        await using var stream = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.Clone();
    }

    /// <summary>Acts out a few services in memory (toggle, brightness, thermostat) so taps can be tried without HA.</summary>
    public Task CallServiceAsync(string domain, string service, string entityId, System.Text.Json.Nodes.JsonObject? data = null,
        CancellationToken ct = default)
    {
        if (States.Get(entityId) is not { } s) return Task.CompletedTask;
        var attributes = new Dictionary<string, JsonElement>(s.Attributes);
        var state = s.State;
        void Set(string key, double value) => attributes[key] = JsonSerializer.SerializeToElement(value, DemoJson.Default.Double);
        var brightness = data is null ? null : data["brightness_pct"];
        var hvacMode = data is null ? null : data["hvac_mode"];
        switch (service)
        {
            case "toggle" when state is "on" or "off":
                state = state == "on" ? "off" : "on";
                break;
            case "turn_on" when brightness is { } pct:
                state = "on";
                Set("brightness", Math.Round(Number(pct) * 2.55));
                break;
            case "set_temperature":
                foreach (var key in (string[])["temperature", "target_temp_low", "target_temp_high"])
                    if (data is not null && data[key] is { } v) Set(key, Number(v));
                break;
            case "set_hvac_mode" when hvacMode is { } mode:
                state = mode.GetValue<string>();
                break;
            default:
                return Task.CompletedTask;
        }
        States.Set(s with { State = state, Attributes = attributes, LastChanged = DateTimeOffset.Now });
        return Task.CompletedTask;
    }

    /// <summary>
    /// Demo events from <c>calendars.json</c>: <c>[{"calendar", "summary", "day", "start", "end", "end_day"}]</c>,
    /// where <c>day</c> counts from today, a missing <c>start</c> means all day, and <c>end_day</c>
    /// (all-day only) is the day it ends before.
    /// </summary>
    public async Task<IReadOnlyList<CalendarEvent>> GetCalendarEventsAsync(IReadOnlyCollection<string> calendars,
        DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default)
    {
        var path = Path.Combine(folder, "calendars.json");
        if (!File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct));
        var today = DateTime.Today;
        var list = new List<CalendarEvent>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var calendar = e.GetProperty("calendar").GetString()!;
            if (!calendars.Contains(calendar)) continue;
            var day = today.AddDays(e.TryGetProperty("day", out var d) ? d.GetInt32() : 0);
            var allDay = !e.TryGetProperty("start", out var s);
            var from = allDay ? day : day + TimeSpan.Parse(s.GetString()!);
            var to = allDay
                ? today.AddDays(e.TryGetProperty("end_day", out var ed) ? ed.GetInt32() : (day - today).Days + 1)
                : day + TimeSpan.Parse(e.GetProperty("end").GetString()!);
            var ev = new CalendarEvent(calendar, e.GetProperty("summary").GetString()!, from, to, allDay,
                e.TryGetProperty("location", out var l) ? l.GetString() : null);
            if (ev.End > start && ev.Start < end) list.Add(ev);
        }
        return list.OrderBy(e => e.Start).ToList();
    }

    /// <summary>
    /// Made-up but stable history: numeric states wander around their current value, on/off states
    /// flip a few times. Seeded by entity id, so previews don't change between runs.
    /// </summary>
    public Task<IReadOnlyDictionary<string, List<HistoryPoint>>> GetHistoryAsync(IReadOnlyCollection<string> entityIds,
        DateTimeOffset start, DateTimeOffset end, bool withAttributes = false, CancellationToken ct = default)
    {
        var map = new Dictionary<string, List<HistoryPoint>>();
        foreach (var id in entityIds)
        {
            if (States.Get(id) is not { } state) continue;
            var random = new Random(StableHash(id));
            var points = new List<HistoryPoint>();
            var step = TimeSpan.FromMinutes(15);
            var steps = (int)((end - start) / step);
            if (state.Domain == "climate")
            {
                // A thermostat: current temperature drifting around the targets, heating in bursts.
                var target = state.GetNumber("temperature") ?? state.GetNumber("target_temp_low") ?? 20;
                for (var i = 0; i <= steps; i++)
                {
                    var current = target - 1.5 + Math.Sin(i * Math.PI * 2 / 40) * 1.5;
                    var attributes = new Dictionary<string, JsonElement>(state.Attributes)
                    {
                        ["current_temperature"] = JsonSerializer.SerializeToElement(Math.Round(current, 1), DemoJson.Default.Double),
                        ["hvac_action"] = JsonSerializer.SerializeToElement(current < target - 0.5 ? "heating" : "idle", DemoJson.Default.String),
                    };
                    points.Add(new HistoryPoint(start + step * i, state.State, attributes));
                }
            }
            else if (state.NumericState is { } current)
            {
                var swing = Math.Max(Math.Abs(current) * 0.25, 1);
                var phase = random.NextDouble() * Math.PI * 2;
                for (var i = 0; i <= steps; i++)
                {
                    var wave = Math.Sin(phase + i * Math.PI * 2 / 96) * swing + (random.NextDouble() - 0.5) * swing * 0.3;
                    var value = i == steps ? current : current + wave * (1 - (double)i / steps * 0.6);
                    points.Add(new HistoryPoint(start + step * i, value.ToString("0.##", CultureInfo.InvariantCulture)));
                }
            }
            else
            {
                var on = state.State == "on";
                for (var i = steps; i >= 0; i -= random.Next(8, 30))
                {
                    points.Add(new HistoryPoint(start + step * i, on ? "on" : "off"));
                    on = !on;
                }
                points.Reverse();
            }
            map[id] = points;
        }
        return Task.FromResult<IReadOnlyDictionary<string, List<HistoryPoint>>>(map);
    }

    /// <summary>A plausible week of weather starting from the entity's current temperature.</summary>
    public Task<IReadOnlyList<ForecastItem>> GetForecastAsync(string weatherEntity, string type, CancellationToken ct = default)
    {
        if (States.Get(weatherEntity) is not { } state) return Task.FromResult<IReadOnlyList<ForecastItem>>([]);
        string[] conditions = ["partlycloudy", "rainy", "cloudy", "sunny", "pouring", "snowy", "sunny"];
        var temperature = state.GetNumber("temperature") ?? 10;
        var hourly = type == "hourly";
        var start = hourly ? new DateTimeOffset(DateTime.Now.Date.AddHours(DateTime.Now.Hour + 1)) : new DateTimeOffset(DateTime.Today);
        var list = Enumerable.Range(0, hourly ? 24 : 7).Select(i => new ForecastItem(
            hourly ? start.AddHours(i) : start.AddDays(i),
            conditions[(i / (hourly ? 4 : 1)) % conditions.Length],
            Math.Round(temperature + Math.Sin(i * 0.9) * 4, 1),
            hourly ? null : Math.Round(temperature - 5 + Math.Cos(i) * 2, 1),
            (i * 37) % 100)).ToList();
        return Task.FromResult<IReadOnlyList<ForecastItem>>(list);
    }

    /// <summary>A JSON number of any CLR type (int or double), as double.</summary>
    private static double Number(System.Text.Json.Nodes.JsonNode node) =>
        double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);

    private static int StableHash(string s)
    {
        unchecked
        {
            var h = 17;
            foreach (var c in s) h = h * 31 + c;
            return h;
        }
    }

    /// <summary>The demo folder's <c>energy.json</c> (an <c>energy/get_prefs</c> result), or empty prefs.</summary>
    public async Task<JsonElement> GetEnergyPrefsAsync(CancellationToken ct = default)
    {
        var path = Path.Combine(folder, "energy.json");
        var json = File.Exists(path) ? await File.ReadAllTextAsync(path, ct) : """{"energy_sources":[],"device_consumption":[]}""";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// Made-up but plausible energy: solar statistics follow a daylight curve, everything else a
    /// household day (morning and evening peaks), scaled by a per-statistic factor. Stable between runs.
    /// </summary>
    public Task<IReadOnlyDictionary<string, List<StatisticChange>>> GetStatisticsAsync(IReadOnlyCollection<string> statisticIds,
        DateTimeOffset start, DateTimeOffset end, string period, CancellationToken ct = default)
    {
        var step = period switch { "5minute" => TimeSpan.FromMinutes(5), "day" => TimeSpan.FromDays(1), _ => TimeSpan.FromHours(1) };
        var map = new Dictionary<string, List<StatisticChange>>();
        foreach (var id in statisticIds)
        {
            var scale = 0.2 + (Math.Abs(StableHash(id)) % 100) / 100.0;
            var solar = id.Contains("solar", StringComparison.OrdinalIgnoreCase);
            var returned = id.Contains("return", StringComparison.OrdinalIgnoreCase) || id.Contains("export", StringComparison.OrdinalIgnoreCase);
            var list = new List<StatisticChange>();
            for (var t = start; t + step <= end + TimeSpan.FromSeconds(1); t += step)
            {
                var hour = t.LocalDateTime.Hour + t.LocalDateTime.Minute / 60.0;
                var daylight = Math.Max(0, Math.Sin((hour - 6) / 12 * Math.PI));
                var household = 0.25 + 0.6 * Math.Exp(-Math.Pow(hour - 8, 2) / 3) + 0.9 * Math.Exp(-Math.Pow(hour - 19, 2) / 4);
                var perHour = solar ? 2.4 * daylight : returned ? 1.2 * Math.Max(0, daylight - 0.55) : household;
                list.Add(new StatisticChange(t, t + step, Math.Round(perHour * scale * step.TotalHours, 3)));
            }
            map[id] = list;
        }
        return Task.FromResult<IReadOnlyDictionary<string, List<StatisticChange>>>(map);
    }

    /// <summary>The demo folder's <c>camera.jpg</c>, for every camera.</summary>
    public async Task<byte[]?> GetCameraImageAsync(string cameraEntity, CancellationToken ct = default)
    {
        var path = Path.Combine(folder, "camera.jpg");
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
    }

    public Task<JsonElement> CommandAsync(System.Text.Json.Nodes.JsonObject command, CancellationToken ct = default) =>
        throw new NotSupportedException("Not available with demo data.");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
