using System.Globalization;
using System.Text.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>One recorded state of an entity, with its attributes when they were asked for.</summary>
public sealed record HistoryPoint(DateTimeOffset Time, string State, IReadOnlyDictionary<string, JsonElement>? Attributes = null)
{
    public double? Value =>
        double.TryParse(State, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>A numeric attribute (e.g. a thermostat's <c>current_temperature</c>).</summary>
    public double? Number(string attribute) =>
        Attributes is not null && Attributes.TryGetValue(attribute, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public string? Text(string attribute) =>
        Attributes is not null && Attributes.TryGetValue(attribute, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>
    /// Parses a <c>history/history_during_period</c> result. Handles the compact form
    /// (<c>{"s": "21.5", "lu": 1765200000.1}</c>, as sent with <c>minimal_response</c>) and the full one.
    /// </summary>
    public static Dictionary<string, List<HistoryPoint>> ParseHistory(JsonElement result)
    {
        var map = new Dictionary<string, List<HistoryPoint>>();
        if (result.ValueKind != JsonValueKind.Object) return map;
        foreach (var entity in result.EnumerateObject())
        {
            var points = new List<HistoryPoint>();
            Dictionary<string, JsonElement>? last = null;
            if (entity.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in entity.Value.EnumerateArray())
                {
                    var state = p.TryGetProperty("s", out var s) ? s.GetString() : p.TryGetProperty("state", out var st) ? st.GetString() : null;
                    if (state is null || !TryTime(p, out var time)) continue;
                    // Attributes ("a" compact, "attributes" full) may be left out when unchanged: carry the last ones forward.
                    if ((p.TryGetProperty("a", out var a) || p.TryGetProperty("attributes", out a)) && a.ValueKind == JsonValueKind.Object)
                        last = a.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone());
                    points.Add(new HistoryPoint(time, state, last));
                }
            }
            points.Sort((a, b) => a.Time.CompareTo(b.Time));
            map[entity.Name] = points;
        }
        return map;
    }

    private static bool TryTime(JsonElement p, out DateTimeOffset time)
    {
        foreach (var key in (string[])["lu", "lc", "last_updated", "last_changed"])
        {
            if (!p.TryGetProperty(key, out var v)) continue;
            if (v.ValueKind == JsonValueKind.Number)
            {
                time = DateTimeOffset.FromUnixTimeMilliseconds((long)(v.GetDouble() * 1000));
                return true;
            }
            if (v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                return true;
        }
        time = default;
        return false;
    }
}

/// <summary>One forecast step from <c>weather.get_forecasts</c>.</summary>
public sealed record ForecastItem(DateTimeOffset Time, string Condition, double? Temperature, double? TemperatureLow,
    double? PrecipitationProbability)
{
    /// <summary>Parses the <c>response</c> of <c>weather.get_forecasts</c>: <c>{"weather.x": {"forecast": [...]}}</c>.</summary>
    public static List<ForecastItem> ParseResponse(JsonElement response, string entityId)
    {
        var list = new List<ForecastItem>();
        if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty(entityId, out var entity)
            || !entity.TryGetProperty("forecast", out var forecast) || forecast.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var f in forecast.EnumerateArray())
        {
            if (!f.TryGetProperty("datetime", out var dt) || !DateTimeOffset.TryParse(dt.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var time))
                continue;
            list.Add(new ForecastItem(time,
                f.TryGetProperty("condition", out var c) ? c.GetString() ?? "" : "",
                Number(f, "temperature"), Number(f, "templow"), Number(f, "precipitation_probability")));
        }
        return list;
    }

    private static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
