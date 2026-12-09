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
        if (entityId.Contains(','))
        {
            foreach (var one in entityId.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                CallServiceAsync(domain, service, one, data, ct);
            return Task.CompletedTask;
        }
        if (States.Get(entityId) is not { } s) return Task.CompletedTask;
        var attributes = new Dictionary<string, JsonElement>(s.Attributes);
        var state = s.State;
        void Set(string key, double value) => attributes[key] = JsonSerializer.SerializeToElement(value, DemoJson.Default.Double);
        var brightness = data is null ? null : data["brightness_pct"];
        var hvacMode = data is null ? null : data["hvac_mode"];
        var humidity = data is null ? null : data["humidity"];
        var item = data is null ? null : data["item"];
        var itemStatus = data is null ? null : data["status"];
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
            case "turn_on" when state is "on" or "off":
                state = "on";
                break;
            case "turn_off" when state is "on" or "off":
                state = "off";
                break;
            case "set_humidity" when humidity is not null:
                Set("humidity", Number(humidity));
                break;
            case "alarm_disarm":
                state = "disarmed";
                break;
            case not null when service.StartsWith("alarm_arm_", StringComparison.Ordinal):
                state = "armed_" + service["alarm_arm_".Length..];
                break;
            case "media_play_pause" when state is "playing" or "paused":
                state = state == "playing" ? "paused" : "playing";
                break;
            case "update_item" when item is not null && itemStatus is not null:
                _todoStatus[(entityId, item.GetValue<string>())] = itemStatus.GetValue<string>();
                state = TodoItemsOf(entityId).Count(i => !i.Completed).ToString(CultureInfo.InvariantCulture);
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
                // Flip between the domain's two everyday states, ending in the current one.
                var (a, b) = state.Domain switch
                {
                    "lock" => ("locked", "unlocked"),
                    "person" or "device_tracker" => ("home", "not_home"),
                    "cover" => ("closed", "open"),
                    _ => ("on", "off"),
                };
                var first = state.State == b ? b : a;
                var flip = first;
                for (var i = steps - random.Next(2, 10); i >= 0; i -= random.Next(8, 30))
                {
                    points.Add(new HistoryPoint(start + step * i, flip));
                    flip = flip == a ? b : a;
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
            // A cost follows the energy it prices: grid_import_cost is grid_import at 0.31 a kWh,
            // grid_export_compensation is grid_export_return at 0.08, gas_cost is the gas at 1.10 a m³.
            var (basis, price) = id switch
            {
                _ when id.EndsWith("_compensation", StringComparison.Ordinal) => (id[..^"_compensation".Length] + "_return", 0.08),
                _ when id.Contains("gas", StringComparison.OrdinalIgnoreCase) && id.EndsWith("_cost", StringComparison.Ordinal) => ("sensor.gas_meter", 1.10),
                _ when id.EndsWith("_cost", StringComparison.Ordinal) => (id[..^"_cost".Length], 0.31),
                _ => (id, 1.0),
            };
            var gas = basis.Contains("gas", StringComparison.OrdinalIgnoreCase);
            var water = basis.Contains("water", StringComparison.OrdinalIgnoreCase);
            var scale = gas || water ? 1 : 0.2 + (Math.Abs(StableHash(basis)) % 100) / 100.0;
            var solar = basis.Contains("solar", StringComparison.OrdinalIgnoreCase);
            var returned = basis.Contains("return", StringComparison.OrdinalIgnoreCase) || basis.Contains("export", StringComparison.OrdinalIgnoreCase);
            var list = new List<StatisticChange>();
            for (var t = start; t + step <= end + TimeSpan.FromSeconds(1); t += step)
            {
                var hour = t.LocalDateTime.Hour + t.LocalDateTime.Minute / 60.0;
                var daylight = Math.Max(0, Math.Sin((hour - 6) / 12 * Math.PI));
                var household = 0.25 + 0.6 * Math.Exp(-Math.Pow(hour - 8, 2) / 3) + 0.9 * Math.Exp(-Math.Pow(hour - 19, 2) / 4);
                // Gas heats mornings and evenings (m³), water comes in bursts (L).
                var heating = 0.05 + 0.5 * Math.Exp(-Math.Pow(hour - 7, 2) / 2) + 0.4 * Math.Exp(-Math.Pow(hour - 18.5, 2) / 3);
                var perHour = solar ? 2.4 * daylight
                    : returned ? 1.2 * Math.Max(0, daylight - 0.55)
                    : gas ? heating
                    : water ? (hour is >= 6.5 and < 8.5 or >= 18 and < 21.5 ? 45 + (hour * 7 % 25) : hour is >= 23 or < 6 ? 0 : 6)
                    : household;
                list.Add(new StatisticChange(t, t + step, Math.Round(perHour * scale * price * step.TotalHours, 3)));
            }
            map[id] = list;
        }
        return Task.FromResult<IReadOnlyDictionary<string, List<StatisticChange>>>(map);
    }

    /// <summary>Statistics made up from each entity's current value: means wander, totals grow steadily. Stable between runs.</summary>
    public Task<IReadOnlyDictionary<string, List<StatisticRow>>> GetStatisticRowsAsync(IReadOnlyCollection<string> statisticIds,
        DateTimeOffset start, DateTimeOffset end, string period, IReadOnlyCollection<string> types, CancellationToken ct = default)
    {
        var map = new Dictionary<string, List<StatisticRow>>();
        foreach (var id in statisticIds)
        {
            if (States.Get(id) is not { NumericState: { } current } state) continue;
            var total = state.GetString("state_class") is "total" or "total_increasing";
            var random = new Random(StableHash(id));
            var list = new List<StatisticRow>();
            var sum = 0.0;
            var t = period switch
            {
                "month" => new DateTimeOffset(start.Year, start.Month, 1, 0, 0, 0, start.Offset),
                "day" or "week" => new DateTimeOffset(start.LocalDateTime.Date, start.Offset),
                _ => start,
            };
            var i = 0;
            while (t < end && i < 2000)
            {
                var next = period switch
                {
                    "5minute" => t.AddMinutes(5), "hour" => t.AddHours(1), "day" => t.AddDays(1), "week" => t.AddDays(7), _ => t.AddMonths(1),
                };
                var hours = (next - t).TotalHours;
                if (total)
                {
                    var change = Math.Round(Math.Max(0.1, current * (0.6 + random.NextDouble() * 0.8)) * Math.Min(hours / 24, 31) , 2);
                    sum += change;
                    list.Add(new StatisticRow(t, next, null, null, null, Math.Round(sum, 2), Math.Round(sum, 2), change));
                }
                else
                {
                    var swing = Math.Max(Math.Abs(current) * 0.12, 0.5);
                    var mean = current + Math.Sin(i * 0.45 + random.NextDouble()) * swing;
                    var spread = swing * (0.4 + random.NextDouble() * 0.5);
                    list.Add(new StatisticRow(t, next, Math.Round(mean, 2), Math.Round(mean - spread, 2), Math.Round(mean + spread, 2), null,
                        Math.Round(mean, 2), null));
                }
                t = next;
                i++;
            }
            map[id] = list;
        }
        return Task.FromResult<IReadOnlyDictionary<string, List<StatisticRow>>>(map);
    }

    public Task<StatisticValue?> GetStatisticValueAsync(string statisticId, System.Text.Json.Nodes.JsonObject period, string type,
        CancellationToken ct = default)
    {
        if (States.Get(statisticId) is not { NumericState: { } current }) return Task.FromResult<StatisticValue?>(null);
        var days = period["calendar"]?["period"]?.GetValue<string>() switch { "day" => 1, "week" => 7, "year" => 340, _ => 24 };
        return Task.FromResult<StatisticValue?>(new StatisticValue(current, Math.Round(current * 0.8, 1), Math.Round(current * 1.2, 1),
            Math.Round(current * days, 1)));
    }

    private readonly Dictionary<(string List, string Uid), string> _todoStatus = new();

    /// <summary>Items from <c>todo.json</c> (<c>{"todo.x": [{"uid", "summary", "status", "due"}]}</c>; a due of "TODAY" means today).</summary>
    private List<TodoItem> TodoItemsOf(string entity)
    {
        var path = Path.Combine(folder, "todo.json");
        if (!File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty(entity, out var items)) return [];
        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return items.EnumerateArray().Select(i =>
        {
            var uid = i.GetProperty("uid").GetString()!;
            var status = _todoStatus.TryGetValue((entity, uid), out var s) ? s : i.GetProperty("status").GetString();
            var due = i.TryGetProperty("due", out var d) ? d.GetString()?.Replace("TODAY", today, StringComparison.Ordinal) : null;
            return new TodoItem(uid, i.GetProperty("summary").GetString()!, status == "completed", due,
                i.TryGetProperty("description", out var desc) ? desc.GetString() : null);
        }).ToList();
    }

    public Task<IReadOnlyList<TodoItem>> GetTodoItemsAsync(string todoEntity, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TodoItem>>(TodoItemsOf(todoEntity));

    /// <summary>Logbook lines from the made-up history: every change of an on/off-like entity. Sensors with units stay out, as in HA.</summary>
    public async Task<IReadOnlyList<LogbookEntry>> GetLogbookAsync(IReadOnlyCollection<string> entityIds, DateTimeOffset start, DateTimeOffset end,
        CancellationToken ct = default)
    {
        var history = await GetHistoryAsync(entityIds.Where(id => States.Get(id) is { Unit: null }).ToList(), start, end, false, ct);
        var list = new List<LogbookEntry>();
        foreach (var (id, points) in history)
        {
            var name = States.Get(id)?.FriendlyName;
            for (var i = 0; i < points.Count; i++)
                if ((i == 0 || points[i].State != points[i - 1].State) && points[i].Time > start)
                    list.Add(new LogbookEntry(points[i].Time, id, name, points[i].State, null));
        }
        return list.OrderByDescending(e => e.When).ToList();
    }

    /// <summary>Areas from <c>areas.json</c>: <c>[{"area_id", "name", "icon", "temperature_entity_id", "entities": [...]}]</c>.</summary>
    public async Task<AreaRegistry> GetAreasAsync(CancellationToken ct = default)
    {
        var path = Path.Combine(folder, "areas.json");
        if (!File.Exists(path)) return AreaRegistry.Empty;
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct));
        var areas = new List<Area>();
        var map = new Dictionary<string, string>();
        foreach (var a in doc.RootElement.EnumerateArray())
        {
            var id = a.GetProperty("area_id").GetString()!;
            string? Text(string name) => a.TryGetProperty(name, out var v) ? v.GetString() : null;
            areas.Add(new Area(id, Text("name") ?? id, Text("icon"), Text("temperature_entity_id"), Text("humidity_entity_id")));
            if (a.TryGetProperty("entities", out var entities))
                foreach (var e in entities.EnumerateArray()) map[e.GetString()!] = id;
        }
        return new AreaRegistry(areas, map);
    }

    /// <summary>The demo folder's <c>camera.jpg</c>, for every picture (media artwork too).</summary>
    public Task<byte[]?> GetImageAsync(string url, CancellationToken ct = default) => GetCameraImageAsync("", ct);

    /// <summary>The grid's price makes a cost statistic, as HA does for a fixed price.</summary>
    public Task<JsonElement> GetEnergyInfoAsync(CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse("""{"cost_sensors":{"sensor.grid_import":"sensor.grid_import_cost","sensor.grid_export_return":"sensor.grid_export_compensation"},"solar_forecast_domains":["demo"]}""");
        return Task.FromResult(doc.RootElement.Clone());
    }

    public Task<string?> GetCurrencyAsync(CancellationToken ct = default) => Task.FromResult<string?>("EUR");

    public Task<string?> GetCo2SignalEntityAsync(CancellationToken ct = default) =>
        Task.FromResult(States.Get("sensor.grid_fossil_fuel_percentage") is null ? null : (string?)"sensor.grid_fossil_fuel_percentage");

    /// <summary>A fossil share of the grid energy that drifts through the day (cleaner around midday).</summary>
    public async Task<IReadOnlyDictionary<DateTimeOffset, double>> GetFossilEnergyAsync(IReadOnlyCollection<string> energyStatisticIds,
        string co2StatisticId, DateTimeOffset start, DateTimeOffset end, string period, CancellationToken ct = default)
    {
        var map = new Dictionary<DateTimeOffset, double>();
        foreach (var rows in (await GetStatisticsAsync(energyStatisticIds, start, end, period, ct)).Values)
            foreach (var row in rows)
            {
                var share = 0.45 - 0.2 * Math.Max(0, Math.Sin((row.Start.LocalDateTime.Hour - 6) / 12.0 * Math.PI));
                map[row.Start] = map.GetValueOrDefault(row.Start) + Math.Round(row.Change * share, 3);
            }
        return map;
    }

    /// <summary>A forecast a little above what the demo solar statistic produces.</summary>
    public Task<JsonElement> GetSolarForecastAsync(CancellationToken ct = default)
    {
        var hours = new System.Text.Json.Nodes.JsonObject();
        var scale = 0.2 + (Math.Abs(StableHash("sensor.solar_production")) % 100) / 100.0;
        for (var h = 0; h < 24; h++)
        {
            var daylight = Math.Max(0, Math.Sin((h + 0.5 - 6) / 12 * Math.PI));
            if (daylight <= 0) continue;
            var time = new DateTimeOffset(DateTime.Today.AddHours(h));
            hours[time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture)] = Math.Round(2.4 * daylight * scale * 1.15 * 1000);
        }
        var root = new System.Text.Json.Nodes.JsonObject { ["demo_forecast"] = new System.Text.Json.Nodes.JsonObject { ["wh_hours"] = hours } };
        using var doc = JsonDocument.Parse(root.ToJsonString());
        return Task.FromResult(doc.RootElement.Clone());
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
