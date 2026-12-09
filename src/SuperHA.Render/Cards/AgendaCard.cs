using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Cards;

/// <summary>
/// Calendars as an e-ink agenda: the next few days, grouped by day, one line per event.
/// Stands in for HA's <c>calendar</c> card and the popular custom calendar cards (Atomic Calendar
/// Revive, Calendar Card Pro, Week Planner), reading their entity and day-count options. With
/// several calendars, each gets its own mark (filled dot, ring, filled square, open square),
/// since colour can't tell them apart.
/// </summary>
public sealed class AgendaCard(JsonElement config) : Card(config)
{
    private const float DayHeight = 36, EventHeight = 30, LocationHeight = 18, TitleHeight = 44;

    private readonly List<string> _calendars = config.FindEntityIds().Where(id => id.StartsWith("calendar.", StringComparison.Ordinal)).ToList();

    private int Days => (int)Math.Clamp(Config.Num("maxDaysToShow") ?? Config.Num("days_to_show") ?? Config.Num("days") ?? 7, 1, 31);

    private int MaxEvents => (int)Math.Clamp(Config.Num("maxEventCount") ?? Config.Num("max_events_to_show") ?? 20, 1, 100);

    private string? Title => Config.Str("title") ?? Config.Str("name");

    public CalendarNeed? Calendar => _calendars.Count == 0 ? null : new CalendarNeed(_calendars, Days);

    public override IEnumerable<DataNeed> Needs => Calendar is { } need ? [need] : [];

    private abstract record Row(float Height);
    private sealed record DayRow(string Label, float Height) : Row(Height);
    private sealed record EventRow(CalendarEvent Event, string When, bool Now, float Height) : Row(Height);
    private sealed record NoteRow(string Text, float Height) : Row(Height);

    private List<Row> Rows(RenderContext ctx)
    {
        var events = ctx.Data.Events(_calendars);
        if (_calendars.Count == 0) return [new NoteRow("No calendars in this card.", EventHeight)];
        if (events is null) return [new NoteRow("Loading calendar…", EventHeight)];

        var now = ctx.Now;
        var today = now.LocalDateTime.Date;
        var last = today.AddDays(Days);
        var upcoming = events
            .Where(e => e.End > now && e.Start.LocalDateTime < last)
            .Take(MaxEvents)
            .ToList();
        if (upcoming.Count == 0) return [new NoteRow(Days == 1 ? "Nothing today." : $"Nothing in the next {Days} days.", EventHeight)];

        var rows = new List<Row>();
        DateTime? day = null;
        foreach (var e in upcoming)
        {
            // An event already under way is listed under today.
            var date = e.Start.LocalDateTime.Date < today ? today : e.Start.LocalDateTime.Date;
            if (date != day)
            {
                rows.Add(new DayRow(DayLabel(date, today), DayHeight));
                day = date;
            }
            var ongoing = e.IsOngoing(now) && !e.AllDay;
            var when = e.AllDay ? "All day" : ongoing ? "Now" : e.Start.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);
            rows.Add(new EventRow(e, when, ongoing, EventHeight + (e.Location is null ? 0 : LocationHeight)));
        }
        return rows;
    }

    private static string DayLabel(DateTime date, DateTime today) =>
        date == today ? "Today"
        : date == today.AddDays(1) ? "Tomorrow"
        : date.ToString("ddd d MMM", CultureInfo.CurrentCulture);

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 + (Title is null ? 0 : TitleHeight) + Rows(ctx).Sum(r => r.Height) - (Title is null ? 6 : 0);

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = rect.Top + t.Pad;
        if (Title is { } title)
        {
            ctx.TextMiddle(title, left, y + 14, 22, Weight.Bold, maxWidth: right - left);
            y += TitleHeight;
        }
        else y -= 6;

        var marks = _calendars.Count > 1;
        var textLeft = left + (marks ? 18 : 0);
        var rows = Rows(ctx);
        // As wide as the widest time ("10:00 AM" in 12-hour locales), so times are never cut.
        var timeWidth = rows.OfType<EventRow>().Select(e => ctx.Measure(e.When, 15, Weight.Bold)).DefaultIfEmpty(40).Max() + 12;
        foreach (var row in rows)
        {
            switch (row)
            {
                case DayRow d:
                    ctx.TextMiddle(d.Label, left, y + 22, 15, Weight.Bold, maxWidth: right - left);
                    break;
                case NoteRow n:
                    ctx.TextMiddle(n.Text, left, y + EventHeight / 2, 15, Weight.Regular, t.Soft, maxWidth: right - left);
                    break;
                case EventRow e:
                    var cy = y + EventHeight / 2;
                    if (marks) DrawMark(ctx, left + 5, cy, _calendars.IndexOf(e.Event.Calendar));
                    ctx.TextMiddle(e.When, textLeft, cy, 15, e.Now ? Weight.Bold : Weight.Medium, e.Now ? t.Ink : t.Soft, maxWidth: timeWidth);
                    ctx.TextMiddle(e.Event.Summary, textLeft + timeWidth, cy, 16, Weight.Regular, maxWidth: right - textLeft - timeWidth);
                    if (e.Event.Location is { } where)
                        ctx.TextMiddle(where, textLeft + timeWidth, cy + 18, 13, Weight.Regular, t.Soft, maxWidth: right - textLeft - timeWidth);
                    break;
            }
            y += row.Height;
        }
    }

    private static void DrawMark(RenderContext ctx, float cx, float cy, int index)
    {
        var ink = ctx.Theme.Ink;
        var square = new SKRect(cx - 5, cy - 5, cx + 5, cy + 5);
        switch (index % 4)
        {
            case 0: ctx.Circle(cx, cy, 5, ink, filled: true); break;
            case 1: ctx.Circle(cx, cy, 5, ink, filled: false, strokeWidth: 2); break;
            case 2: ctx.Fill(square, ink); break;
            default: ctx.Stroke(square, ink, 2); break;
        }
    }
}
