using System.Globalization;
using System.Text.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>One period of a long-term statistic (<c>recorder/statistics_during_period</c>); missing types are null.</summary>
public sealed record StatisticRow(DateTimeOffset Start, DateTimeOffset End, double? Mean, double? Min, double? Max, double? Sum,
    double? State, double? Change)
{
    public double? Get(string type) => type switch
    {
        "mean" => Mean,
        "min" => Min,
        "max" => Max,
        "sum" => Sum,
        "state" => State,
        "change" => Change,
        _ => null,
    };

    /// <summary>Parses <c>{"sensor.x": [{"start": ms, "end": ms, "mean": 21.2, ...}]}</c>.</summary>
    public static Dictionary<string, List<StatisticRow>> Parse(JsonElement result)
    {
        var map = new Dictionary<string, List<StatisticRow>>();
        if (result.ValueKind != JsonValueKind.Object) return map;
        foreach (var stat in result.EnumerateObject())
        {
            var list = new List<StatisticRow>();
            if (stat.Value.ValueKind == JsonValueKind.Array)
                foreach (var row in stat.Value.EnumerateArray())
                    if (Json.Time(row, "start") is { } start && Json.Time(row, "end") is { } end)
                        list.Add(new StatisticRow(start, end, Json.Number(row, "mean"), Json.Number(row, "min"), Json.Number(row, "max"),
                            Json.Number(row, "sum"), Json.Number(row, "state"), Json.Number(row, "change")));
            map[stat.Name] = list;
        }
        return map;
    }
}

/// <summary>A statistic over one period (<c>recorder/statistic_during_period</c>), e.g. this month's change.</summary>
public sealed record StatisticValue(double? Mean, double? Min, double? Max, double? Change)
{
    public double? Get(string type) => type switch
    {
        "mean" => Mean,
        "min" => Min,
        "max" => Max,
        "change" => Change,
        _ => null,
    };

    public static StatisticValue Parse(JsonElement result) =>
        new(Json.Number(result, "mean"), Json.Number(result, "min"), Json.Number(result, "max"), Json.Number(result, "change"));
}

/// <summary>An item of a to-do list entity (<c>todo/item/list</c>).</summary>
public sealed record TodoItem(string Uid, string Summary, bool Completed, string? Due, string? Description)
{
    /// <summary>Parses <c>{"items": [{"uid", "summary", "status": "needs_action" | "completed", "due", "description"}]}</c>.</summary>
    public static List<TodoItem> ParseList(JsonElement result)
    {
        var list = new List<TodoItem>();
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var item in items.EnumerateArray())
        {
            if (Json.Text(item, "summary") is not { } summary) continue;
            list.Add(new TodoItem(Json.Text(item, "uid") ?? summary, summary, Json.Text(item, "status") == "completed",
                Json.Text(item, "due"), Json.Text(item, "description")));
        }
        return list;
    }
}

/// <summary>One logbook line (<c>logbook/get_events</c>): a state change, or an event with its own message.</summary>
public sealed record LogbookEntry(DateTimeOffset When, string? EntityId, string? Name, string? State, string? Message)
{
    /// <summary>Parses <c>[{"when": 1765200000.1, "entity_id", "state", "name", "message"}]</c>, newest first.</summary>
    public static List<LogbookEntry> Parse(JsonElement result)
    {
        var list = new List<LogbookEntry>();
        if (result.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in result.EnumerateArray())
        {
            if (Json.Time(e, "when", seconds: true) is not { } when) continue;
            list.Add(new LogbookEntry(when, Json.Text(e, "entity_id"), Json.Text(e, "name"), Json.Text(e, "state"), Json.Text(e, "message")));
        }
        list.Sort((a, b) => b.When.CompareTo(a.When));
        return list;
    }
}

/// <param name="TemperatureEntity">The area's chosen temperature sensor, if one is set in HA.</param>
public sealed record Area(string Id, string Name, string? Icon, string? TemperatureEntity, string? HumidityEntity);

/// <summary>
/// The area registry plus which area each entity is in (its own, or else its device's). Hidden
/// entities and config/diagnostic ones are left out, as HA's area card does.
/// </summary>
public sealed record AreaRegistry(IReadOnlyList<Area> Areas, IReadOnlyDictionary<string, string> EntityAreas)
{
    public static readonly AreaRegistry Empty = new([], new Dictionary<string, string>());

    public Area? Find(string? idOrName) => idOrName is null ? null
        : Areas.FirstOrDefault(a => a.Id == idOrName) ?? Areas.FirstOrDefault(a => string.Equals(a.Name, idOrName, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<string> EntitiesIn(string areaId) => EntityAreas.Where(p => p.Value == areaId).Select(p => p.Key).Order(StringComparer.Ordinal);

    /// <summary>
    /// From <c>config/area_registry/list</c>, <c>config/entity_registry/list_for_display</c> (compact:
    /// <c>{"entities": [{"ei", "di", "ai", "ec", "hb"}]}</c>) and <c>config/device_registry/list</c>.
    /// </summary>
    public static AreaRegistry Parse(JsonElement areas, JsonElement entities, JsonElement devices)
    {
        var list = new List<Area>();
        if (areas.ValueKind == JsonValueKind.Array)
            foreach (var a in areas.EnumerateArray())
                if (Json.Text(a, "area_id") is { } id)
                    list.Add(new Area(id, Json.Text(a, "name") ?? id, Json.Text(a, "icon"), Json.Text(a, "temperature_entity_id"),
                        Json.Text(a, "humidity_entity_id")));

        var deviceAreas = new Dictionary<string, string>();
        if (devices.ValueKind == JsonValueKind.Array)
            foreach (var d in devices.EnumerateArray())
                if (Json.Text(d, "id") is { } id && Json.Text(d, "area_id") is { } area)
                    deviceAreas[id] = area;

        var map = new Dictionary<string, string>();
        var rows = entities.ValueKind == JsonValueKind.Object && entities.TryGetProperty("entities", out var e) ? e : entities;
        if (rows.ValueKind == JsonValueKind.Array)
            foreach (var row in rows.EnumerateArray())
            {
                if ((Json.Text(row, "ei") ?? Json.Text(row, "entity_id")) is not { } entityId) continue;
                if (row.TryGetProperty("ec", out _) || row.TryGetProperty("hb", out _)) continue; // config, diagnostic or hidden
                var area = Json.Text(row, "ai") ?? Json.Text(row, "area_id");
                if (area is null && (Json.Text(row, "di") ?? Json.Text(row, "device_id")) is { } device) deviceAreas.TryGetValue(device, out area);
                if (area is not null) map[entityId] = area;
            }
        return new AreaRegistry(list, map);
    }
}

/// <summary>Small forgiving readers for HA's JSON replies.</summary>
internal static class Json
{
    public static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    /// <summary>A time given as an ISO string, or as a Unix number (milliseconds, or seconds with <paramref name="seconds"/>).</summary>
    public static DateTimeOffset? Time(JsonElement e, string name, bool seconds = false)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number)
            return DateTimeOffset.FromUnixTimeMilliseconds((long)(v.GetDouble() * (seconds ? 1000 : 1)));
        return v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t : null;
    }
}
