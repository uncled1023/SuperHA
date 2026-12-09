using System.Globalization;
using System.Text.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>One event from <c>calendar.get_events</c>. All-day events start at local midnight.</summary>
public sealed record CalendarEvent(string Calendar, string Summary, DateTimeOffset Start, DateTimeOffset End, bool AllDay,
    string? Location = null)
{
    public bool IsOngoing(DateTimeOffset now) => Start <= now && now < End;

    /// <summary>Parses the <c>response</c> of a <c>calendar.get_events</c> call: <c>{"calendar.x": {"events": [...]}}</c>.</summary>
    public static List<CalendarEvent> ParseResponse(JsonElement response)
    {
        var list = new List<CalendarEvent>();
        if (response.ValueKind != JsonValueKind.Object) return list;
        foreach (var calendar in response.EnumerateObject())
        {
            if (!calendar.Value.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) continue;
            foreach (var e in events.EnumerateArray())
            {
                if (!TryTime(e, "start", out var start, out var allDay)) continue;
                if (!TryTime(e, "end", out var end, out _)) end = start.AddHours(allDay ? 24 : 1);
                list.Add(new CalendarEvent(calendar.Name, Text(e, "summary") ?? "(no title)", start, end, allDay, Text(e, "location")));
            }
        }
        list.Sort((a, b) => a.Start.CompareTo(b.Start));
        return list;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    /// <summary>"2026-12-10" (all day, local midnight) or "2026-12-08T18:30:00-08:00".</summary>
    private static bool TryTime(JsonElement e, string name, out DateTimeOffset value, out bool allDay)
    {
        value = default;
        allDay = false;
        if (Text(e, name) is not { } s) return false;
        if (s.Length == 10 && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
            value = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
            allDay = true;
            return true;
        }
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
}
