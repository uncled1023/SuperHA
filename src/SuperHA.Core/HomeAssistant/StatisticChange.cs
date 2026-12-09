using System.Text.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>How much a statistic (e.g. kWh imported from the grid) changed in one period.</summary>
public sealed record StatisticChange(DateTimeOffset Start, DateTimeOffset End, double Change)
{
    /// <summary>Parses <c>{"sensor.x": [{"start": 1765180800000, "end": ..., "change": 0.42}]}</c> (times in ms).</summary>
    public static Dictionary<string, List<StatisticChange>> Parse(JsonElement result)
    {
        var map = new Dictionary<string, List<StatisticChange>>();
        if (result.ValueKind != JsonValueKind.Object) return map;
        foreach (var stat in result.EnumerateObject())
        {
            var list = new List<StatisticChange>();
            if (stat.Value.ValueKind == JsonValueKind.Array)
                foreach (var row in stat.Value.EnumerateArray())
                    if (Time(row, "start") is { } start && Time(row, "end") is { } end)
                        list.Add(new StatisticChange(start, end,
                            row.TryGetProperty("change", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetDouble() : 0));
            map[stat.Name] = list;
        }
        return map;
    }

    private static DateTimeOffset? Time(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return DateTimeOffset.FromUnixTimeMilliseconds((long)v.GetDouble());
        return v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : null;
    }
}
