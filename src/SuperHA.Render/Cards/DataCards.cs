using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: statistic</c>: one long-term statistic over a period (default: this month's change),
/// e.g. energy used this month or the lowest temperature this week.
/// </summary>
public sealed class StatisticCard(JsonElement config) : Card(config)
{
    public override int DefaultGridColumns => 6;

    private string StatType => Config.Str("stat_type") ?? "change";

    private string PeriodJson
    {
        get
        {
            var period = Config.Obj("period");
            return period.ValueKind == JsonValueKind.Object ? period.GetRawText() : """{"calendar":{"period":"month"}}""";
        }
    }

    private StatisticValueNeed? Need => Config.Str("entity") is { } id ? new StatisticValueNeed(id, PeriodJson, StatType) : null;

    public override IEnumerable<DataNeed> Needs => Need is { } n ? [n] : [];

    public override float Measure(RenderContext ctx, float width) => ctx.Theme.Pad * 2 + 30 + 50 + 22;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var top = rect.Top + t.Pad;

        if (ctx.Icon(EntityIcons.For(state, Config.Str("icon")), right - 12, top + 13, 24, t.Soft)) right -= 30;
        // Shrink a little before cutting the name short: half-width cards are narrow.
        var name = nameOverride ?? state?.FriendlyName ?? entityId ?? "";
        ctx.TextMiddle(name, left, top + 13, ctx.Fit(name, 16, 13, Weight.Medium, right - left), Weight.Medium, t.Soft, maxWidth: right - left);
        right = rect.Right - t.Pad;

        string value;
        if (Need is not { } need) value = "—";
        else if (!ctx.Data.TryStatistic(need, out var stat)) value = "…";
        else value = stat?.Get(StatType) is { } v ? StateFormatter.Number(v) : "—";
        var size = 40f;
        while (size > 20 && ctx.Measure(value, size, Weight.Bold) > right - left - 60) size -= 2;
        ctx.Text(value, left, top + 30 + 40, size, Weight.Bold, maxWidth: right - left);
        if ((Config.Str("unit") ?? state?.Unit) is { } unit && value is not ("—" or "…"))
            ctx.Text(unit, left + ctx.Measure(value, size, Weight.Bold) + 6, top + 30 + 40, 18, Weight.Medium, t.Soft);
        ctx.TextMiddle(PeriodLabel(Config), left, rect.Bottom - t.Pad - 9, 14, Weight.Regular, t.Soft, maxWidth: right - left);
    }

    /// <summary>"This month", "Yesterday", "Last 7 days"... what the card's <c>period</c> covers.</summary>
    public static string PeriodLabel(JsonElement config)
    {
        var period = config.Obj("period");
        var calendar = period.Obj("calendar");
        if (period.ValueKind != JsonValueKind.Object || calendar.ValueKind == JsonValueKind.Object)
        {
            var unit = calendar.Str("period") ?? "month";
            var offset = (int)(calendar.Num("offset") ?? 0);
            return (unit, offset) switch
            {
                ("day", 0) => "Today",
                ("day", -1) => "Yesterday",
                (_, 0) => "This " + unit,
                (_, -1) => "Last " + unit,
                _ => $"{StateFormatter.Titleize(unit)} {offset:+0;-0}",
            };
        }
        if (period.Obj("rolling_window").Obj("duration") is { ValueKind: JsonValueKind.Object } duration)
        {
            var parts = new List<string>();
            foreach (var key in (string[])["days", "hours", "minutes"])
                if (duration.Num(key) is { } n and > 0) parts.Add($"{StateFormatter.Number(n)} {(n == 1 ? key.TrimEnd('s') : key)}");
            return parts.Count > 0 ? "Last " + string.Join(" ", parts) : "Rolling window";
        }
        var fixedPeriod = period.Obj("fixed_period");
        if (fixedPeriod.ValueKind == JsonValueKind.Object)
        {
            static string Day(string? iso) => iso is not null && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.LocalDateTime.ToString("d MMM", CultureInfo.CurrentCulture) : "…";
            return $"{Day(fixedPeriod.Str("start"))} – {Day(fixedPeriod.Str("end"))}";
        }
        return "";
    }
}

/// <summary>
/// <c>type: statistics-graph</c>: long-term statistics over <c>days_to_show</c> (default 30). Means
/// are a line with the min–max range shaded behind it; totals (or <c>chart_type: bar</c>) are bars
/// of each period's change. Several entities are told apart by line style or bar fill.
/// </summary>
public sealed class StatisticsGraphCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, LegendRow = 24, PlotHeight = 150, AxisLabels = 22;

    private readonly List<EntityRef> _entities = config.Arr("entities").Select(EntityRef.Parse)
        .Concat(config.Str("entity") is { } single ? [new EntityRef(single, null, null, default)] : [])
        .Where(e => e.EntityId is not null).ToList();

    private double Days => Math.Clamp(Config.Num("days_to_show") ?? 30, 0.1, 3650);
    private string? Title => Config.Str("title");

    /// <summary>HA's automatic period: 5-minute rows for a day or less, hourly up to a week, daily up to a few months, then monthly.</summary>
    private string Period => Config.Str("period") ?? (Days <= 1 ? "5minute" : Days <= 7 ? "hour" : Days <= 100 ? "day" : "month");

    private List<string> ConfiguredTypes => Config.Arr("stat_types").Select(s => s.GetString()).OfType<string>().ToList();

    private StatisticsNeed? Need => _entities.Count == 0 ? null
        : new StatisticsNeed(_entities.Select(e => e.EntityId!).ToList(), Period, Days,
            ConfiguredTypes.Count > 0 ? ConfiguredTypes : ["mean", "min", "max", "change"]);

    public override IEnumerable<DataNeed> Needs => Need is { } n ? [n] : [];

    /// <summary>Totals (energy, water...) are bars of their change; measurements are lines of their mean.</summary>
    private bool IsTotal(EntityState? s) => ConfiguredTypes.Count > 0
        ? ConfiguredTypes.All(x => x is "change" or "sum" or "state") && ConfiguredTypes.Contains("change")
        : s?.GetString("state_class") is "total" or "total_increasing";

    private bool Bars(RenderContext ctx) =>
        Config.Str("chart_type") == "bar" || _entities.All(e => IsTotal(ctx.State(e.EntityId)));

    private bool HideLegend => Config.Bool("hide_legend") == true;

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 + (Title is null ? 0 : TitleHeight) + (HideLegend ? 0 : _entities.Count * LegendRow) + PlotHeight + AxisLabels;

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
        if (Need is not { } need) return;

        var bars = Bars(ctx);
        var data = _entities.Select(e => ctx.Data.Statistics(need, e.EntityId!)).ToList();
        if (!HideLegend)
            for (var i = 0; i < _entities.Count; i++)
            {
                var state = ctx.State(_entities[i].EntityId);
                if (_entities.Count > 1)
                {
                    if (bars) ctx.Fill(SKRect.Create(left, y + LegendRow / 2 - 6, 22, 12), BarColor(t, i), 2);
                    else Chart.DrawLegendSwatch(ctx, left, y + LegendRow / 2, i);
                }
                // Bars of change: the total over the window (a meter's own reading means nothing here). Lines: the value now.
                var value = bars
                    ? data[i] is { } rows ? EnergyChart.Amount(rows.Where(r => r.Start >= ctx.Now.AddDays(-Days)).Sum(r => r.Change ?? 0), state?.Unit ?? "") : "…"
                    : state is null ? "—" : StateFormatter.Value(state);
                var nameLeft = left + (_entities.Count > 1 ? 30 : 0);
                ctx.TextMiddle(value, right, y + LegendRow / 2, 15, Weight.Bold, align: SKTextAlign.Right);
                ctx.TextMiddle(_entities[i].DisplayName(state), nameLeft, y + LegendRow / 2, 15, Weight.Regular,
                    maxWidth: right - nameLeft - ctx.Measure(value, 15, Weight.Bold) - 12);
                y += LegendRow;
            }

        var plot = new SKRect(left, y + 6, right, y + PlotHeight);
        if (data.Any(d => d is null))
        {
            ctx.TextMiddle("Loading statistics…", plot.MidX, plot.MidY, 14, Weight.Regular, t.Soft, SKTextAlign.Center);
            return;
        }
        var end = ctx.Now;
        var start = end.AddDays(-Days);
        var unit = Config.Str("unit") ?? ctx.State(_entities[0].EntityId)?.Unit;
        if (bars) DrawBars(ctx, plot, data!, start, end, unit);
        else DrawMeans(ctx, plot, data!, start, end, unit);
    }

    private static SKColor BarColor(Theme t, int i) => (i % 3) switch { 0 => t.Ink, 1 => t.Rule, _ => t.Wash };

    /// <summary>Left-gutter min/max labels and start/end dates under the plot; returns the plot area left for data.</summary>
    private SKRect Axes(RenderContext ctx, SKRect plot, double min, double max, DateTimeOffset start, DateTimeOffset end, string? unit)
    {
        var t = ctx.Theme;
        var suffix = string.IsNullOrEmpty(unit) ? "" : " " + unit;
        var top = StateFormatter.Number(max) + suffix;
        var bottom = StateFormatter.Number(min) + suffix;
        var gutter = Math.Max(ctx.Measure(top, 12, Weight.Medium), ctx.Measure(bottom, 12, Weight.Medium)) + 8;
        ctx.TextMiddle(top, plot.Left, plot.Top + 6, 12, Weight.Medium, t.Soft);
        ctx.TextMiddle(bottom, plot.Left, plot.Bottom - 6, 12, Weight.Medium, t.Soft);
        var format = Period is "5minute" or "hour" && Days <= 2 ? "HH:mm" : Period == "month" ? "MMM yyyy" : "d MMM";
        ctx.TextMiddle(start.LocalDateTime.ToString(format, CultureInfo.CurrentCulture), plot.Left + gutter, plot.Bottom + 12, 12, Weight.Regular, t.Soft);
        ctx.TextMiddle(end.LocalDateTime.ToString(format, CultureInfo.CurrentCulture), plot.Right, plot.Bottom + 12, 12, Weight.Regular, t.Soft,
            SKTextAlign.Right);
        var area = new SKRect(plot.Left + gutter, plot.Top, plot.Right, plot.Bottom);
        ctx.Line(area.Left, area.Top, area.Right, area.Top, t.Rule, 1);
        ctx.Line(area.Left, area.Bottom, area.Right, area.Bottom, t.Rule, 1);
        return area;
    }

    private void DrawMeans(RenderContext ctx, SKRect plot, List<IReadOnlyList<StatisticRow>> data, DateTimeOffset start, DateTimeOffset end, string? unit)
    {
        var t = ctx.Theme;
        var values = data.SelectMany(rows => rows.SelectMany(r => new[] { r.Mean ?? r.State, r.Min, r.Max })).OfType<double>().ToList();
        if (values.Count == 0)
        {
            ctx.TextMiddle("No statistics for this period", plot.MidX, plot.MidY, 14, Weight.Regular, t.Soft, SKTextAlign.Center);
            return;
        }
        var (min, max) = (values.Min(), values.Max());
        if (max - min < 1e-6) { min -= 1; max += 1; }
        var area = Axes(ctx, plot, min, max, start, end, unit);
        var span = (end - start).TotalSeconds;
        float X(DateTimeOffset time) => area.Left + (float)Math.Clamp((time - start).TotalSeconds / span, 0, 1) * area.Width;
        float Y(double v) => area.Bottom - (float)((v - min) / (max - min)) * area.Height;
        DateTimeOffset Mid(StatisticRow r) => r.Start + (r.End - r.Start) / 2;

        ctx.Canvas.Save();
        ctx.Canvas.ClipRect(SKRect.Inflate(area, 2, 2));
        // The min–max range, shaded, when there's one entity (several would hide each other).
        if (data.Count == 1)
        {
            var ranged = data[0].Where(r => r.Min is not null && r.Max is not null).ToList();
            if (ranged.Count > 1)
            {
                using var band = new SKPathBuilder();
                band.MoveTo(X(Mid(ranged[0])), Y(ranged[0].Max!.Value));
                foreach (var r in ranged.Skip(1)) band.LineTo(X(Mid(r)), Y(r.Max!.Value));
                foreach (var r in Enumerable.Reverse(ranged)) band.LineTo(X(Mid(r)), Y(r.Min!.Value));
                band.Close();
                using var path = band.Detach();
                using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = t.Wash };
                ctx.Canvas.DrawPath(path, paint);
            }
        }
        for (var i = 0; i < data.Count; i++)
        {
            var points = data[i].Where(r => (r.Mean ?? r.State) is not null).ToList();
            if (points.Count == 0) continue;
            using var builder = new SKPathBuilder();
            builder.MoveTo(X(Mid(points[0])), Y((points[0].Mean ?? points[0].State)!.Value));
            foreach (var r in points.Skip(1)) builder.LineTo(X(Mid(r)), Y((r.Mean ?? r.State)!.Value));
            using var path = builder.Detach();
            using var paint = Chart.LinePaint(t.Ink, i, 2.5f);
            ctx.Canvas.DrawPath(path, paint);
        }
        ctx.Canvas.Restore();
    }

    private void DrawBars(RenderContext ctx, SKRect plot, List<IReadOnlyList<StatisticRow>> data, DateTimeOffset start, DateTimeOffset end, string? unit)
    {
        var t = ctx.Theme;
        var values = data.SelectMany(rows => rows.Select(r => r.Change)).OfType<double>().ToList();
        if (values.Count == 0)
        {
            ctx.TextMiddle("No statistics for this period", plot.MidX, plot.MidY, 14, Weight.Regular, t.Soft, SKTextAlign.Center);
            return;
        }
        var max = Math.Max(values.Max(), 0);
        var min = Math.Min(values.Min(), 0);
        if (max - min < 1e-6) max = min + 1;
        var area = Axes(ctx, plot, min, max, start, end, unit);
        var span = (end - start).TotalSeconds;
        float X(DateTimeOffset time) => area.Left + (float)Math.Clamp((time - start).TotalSeconds / span, 0, 1) * area.Width;
        float Y(double v) => area.Bottom - (float)((v - min) / (max - min)) * area.Height;
        var zero = Y(0);
        for (var i = 0; i < data.Count; i++)
            foreach (var r in data[i])
            {
                // A period that began before the window would be cut off at the edge: leave it out.
                if (r.Change is not { } change || r.Start < start) continue;
                var x0 = X(r.Start);
                var x1 = x0 + (float)((r.End - r.Start).TotalSeconds / span) * area.Width; // the period under way runs past "now"
                var slot = (x1 - x0) * 0.8f / data.Count;
                var left = x0 + (x1 - x0) * 0.1f + i * slot;
                var bar = new SKRect(left, Math.Min(zero, Y(change)), left + Math.Max(1, slot - 1), Math.Max(zero, Y(change)));
                bar.Intersect(area);
                ctx.Fill(bar, BarColor(t, i));
            }
    }
}

/// <summary>
/// <c>type: todo-list</c> (and the older <c>shopping-list</c>): open items with a box to tick
/// (tapping one completes it), then completed ones struck through unless <c>hide_completed</c>.
/// </summary>
public sealed class TodoListCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, Row = 44, RowWithNote = 58, SectionHeight = 36, MaxOpen = 12, MaxDone = 5;

    private string Entity => Config.Str("entity") ?? (Type == "shopping-list" ? "todo.shopping_list" : "");

    public override IEnumerable<DataNeed> Needs => Entity.Length > 0 ? [new TodoNeed(Entity)] : [];

    private bool HideCompleted => Config.Bool("hide_completed") == true;

    private (List<TodoItem> Open, List<TodoItem> Done, int MoreOpen, int MoreDone)? Items(RenderContext ctx)
    {
        if (ctx.Data.Todo(Entity) is not { } items) return null;
        IEnumerable<TodoItem> open = items.Where(i => !i.Completed);
        open = Config.Str("display_order") switch
        {
            "alpha_asc" => open.OrderBy(i => i.Summary, StringComparer.CurrentCultureIgnoreCase),
            "alpha_desc" => open.OrderByDescending(i => i.Summary, StringComparer.CurrentCultureIgnoreCase),
            "duedate_asc" => open.OrderBy(i => i.Due is null).ThenBy(i => i.Due, StringComparer.Ordinal),
            "duedate_desc" => open.OrderBy(i => i.Due is null).ThenByDescending(i => i.Due, StringComparer.Ordinal),
            _ => open,
        };
        var openList = open.ToList();
        var done = HideCompleted ? [] : items.Where(i => i.Completed).ToList();
        return (openList.Take((int)MaxOpen).ToList(), done.Take((int)MaxDone).ToList(),
            Math.Max(0, openList.Count - (int)MaxOpen), Math.Max(0, done.Count - (int)MaxDone));
    }

    private static bool HasNote(TodoItem i) => i.Due is not null || !string.IsNullOrWhiteSpace(i.Description);

    public override float Measure(RenderContext ctx, float width)
    {
        var height = ctx.Theme.Pad * 2 + TitleHeight;
        if (Items(ctx) is not { } items) return height + Row;
        height += items.Open.Sum(i => HasNote(i) ? RowWithNote : Row) + (items.MoreOpen > 0 ? 28 : 0);
        if (items.Open.Count == 0) height += Row;
        if (items.Done.Count > 0) height += SectionHeight + items.Done.Count * Row + (items.MoreDone > 0 ? 28 : 0);
        return height;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = rect.Top + t.Pad;
        var state = ctx.State(Entity);
        ctx.TextMiddle(Config.Str("title") ?? state?.FriendlyName ?? "To-do list", left, y + 14, 22, Weight.Bold, maxWidth: right - left - 40);
        if (state?.NumericState is { } count) ctx.TextMiddle(StateFormatter.Number(count), right, y + 14, 18, Weight.Bold, t.Soft, SKTextAlign.Right);
        y += TitleHeight;

        if (Items(ctx) is not { } items)
        {
            ctx.TextMiddle(state is null ? "List not found" : "Loading…", left, y + Row / 2, 15, Weight.Regular, t.Soft);
            return;
        }
        if (items.Open.Count == 0)
        {
            ctx.TextMiddle("Nothing to do", left, y + Row / 2, 16, Weight.Regular, t.Soft);
            y += Row;
        }
        foreach (var item in items.Open)
        {
            var h = HasNote(item) ? RowWithNote : Row;
            DrawItem(ctx, item, left, right, y, h);
            y += h;
        }
        if (items.MoreOpen > 0)
        {
            ctx.TextMiddle($"+ {items.MoreOpen} more", left + 34, y + 12, 14, Weight.Medium, t.Soft);
            y += 28;
        }
        if (items.Done.Count == 0) return;
        ctx.Line(left, y + 6, right, y + 6, t.Rule, 1.5f);
        ctx.TextMiddle("COMPLETED", left, y + 24, 13, Weight.Medium, t.Soft);
        y += SectionHeight;
        foreach (var item in items.Done)
        {
            DrawItem(ctx, item, left, right, y, Row);
            y += Row;
        }
        if (items.MoreDone > 0) ctx.TextMiddle($"+ {items.MoreDone} more", left + 34, y + 12, 14, Weight.Medium, t.Soft);
    }

    private void DrawItem(RenderContext ctx, TodoItem item, float left, float right, float y, float h)
    {
        var t = ctx.Theme;
        var cy = y + (h == Row ? h / 2 : 20);
        var box = new SKRect(left, cy - 11, left + 22, cy + 11);
        var color = item.Completed ? t.Soft : t.Ink;
        if (item.Completed)
        {
            ctx.Fill(box, t.Soft, 4);
            ctx.Line(box.Left + 5, box.MidY, box.Left + 9, box.Bottom - 6, t.Paper, 2.5f);
            ctx.Line(box.Left + 9, box.Bottom - 6, box.Right - 5, box.Top + 6, t.Paper, 2.5f);
        }
        else ctx.Stroke(box, t.Ink, 2, 4);
        var textLeft = left + 34;
        ctx.TextMiddle(item.Summary, textLeft, cy, 17, Weight.Regular, color, maxWidth: right - textLeft);
        if (item.Completed)
        {
            var w = Math.Min(ctx.Measure(item.Summary, 17), right - textLeft);
            ctx.Line(textLeft, cy, textLeft + w, cy, t.Soft, 1.5f);
        }
        else if (HasNote(item))
        {
            var note = string.Join(" · ", new[] { DueText(item.Due, ctx.Now), item.Description }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var overdue = Overdue(item.Due, ctx.Now);
            ctx.TextMiddle(note, textLeft, cy + 20, 13, overdue ? Weight.Bold : Weight.Regular, overdue ? t.Ink : t.Soft, maxWidth: right - textLeft);
        }
        ctx.AddServiceHit(new SKRect(left - 4, y, right, y + h), new ServiceCall("todo", "update_item", Entity,
            new JsonObject { ["item"] = item.Uid, ["status"] = item.Completed ? "needs_action" : "completed" }));
    }

    private static DateTimeOffset? ParseDue(string? due, DateTimeOffset now)
    {
        if (due is null) return null;
        if (DateTime.TryParseExact(due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return new DateTimeOffset(day.AddDays(1).AddTicks(-1), now.Offset); // a date is due by the end of that day
        return DateTimeOffset.TryParse(due, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
    }

    private static bool Overdue(string? due, DateTimeOffset now) => ParseDue(due, now) is { } d && d < now;

    public static string? DueText(string? due, DateTimeOffset now)
    {
        if (ParseDue(due, now) is not { } d) return due;
        var hasTime = due!.Length > 10;
        var days = (d.LocalDateTime.Date - now.LocalDateTime.Date).Days;
        var day = days switch
        {
            0 => "Today",
            1 => "Tomorrow",
            -1 => "Yesterday",
            _ => d.LocalDateTime.ToString("ddd d MMM", CultureInfo.CurrentCulture),
        };
        var text = hasTime ? $"{day} {d.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}" : day;
        return d < now ? "Overdue · " + text : "Due " + text;
    }
}

/// <summary>
/// <c>type: logbook</c>: what happened to these entities over <c>hours_to_show</c> (default 24),
/// newest first: an icon, "Front door opened", and how long ago.
/// </summary>
public sealed class LogbookCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, Row = 48, MaxRows = 10;

    private readonly List<string> _entities = config.Arr("entities").Select(EntityRef.Parse).Select(e => e.EntityId)
        .Concat(config.Obj("target").Arr("entity_id").Select(e => e.GetString()))
        .Concat([config.Obj("target").Str("entity_id")])
        .OfType<string>().Distinct().ToList();

    private double Hours => Math.Clamp(Config.Num("hours_to_show") ?? 24, 0.1, 24 * 30);

    public override IEnumerable<DataNeed> Needs => _entities.Count == 0 ? [] : [new LogbookNeed(_entities, Hours)];

    private IReadOnlyList<LogbookEntry>? Entries(RenderContext ctx) =>
        _entities.Count == 0 ? [] : ctx.Data.Logbook(_entities)?.Where(e => e.When >= ctx.Now.AddHours(-Hours)).Take((int)MaxRows).ToList();

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 + (Config.Str("title") is null ? 0 : TitleHeight) + Math.Max(1, Entries(ctx)?.Count ?? 1) * Row;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = rect.Top + t.Pad;
        if (Config.Str("title") is { } title)
        {
            ctx.TextMiddle(title, left, y + 14, 22, Weight.Bold, maxWidth: right - left);
            y += TitleHeight;
        }
        if (Entries(ctx) is not { } entries)
        {
            ctx.TextMiddle("Loading…", left, y + Row / 2, 15, Weight.Regular, t.Soft);
            return;
        }
        if (entries.Count == 0)
        {
            ctx.TextMiddle($"Nothing in the last {StateFormatter.Number(Hours)} hours", left, y + Row / 2, 15, Weight.Regular, t.Soft);
            return;
        }
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var cy = y + Row / 2;
            var current = ctx.State(e.EntityId);
            var probe = current is null || e.State is null ? current : current with { State = e.State };
            if (!ctx.Icon(EntityIcons.For(probe, null), left + 12, cy, 24, t.Ink))
                ctx.StateDot(left + 12, cy, 8, probe is not null && StateFormatter.IsActive(probe), probe?.IsAvailable ?? true);
            var when = Features.Ago(e.When, ctx.Now);
            var time = e.When.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);
            var textLeft = left + 34;
            var rightWidth = Math.Max(ctx.Measure(when, 13, Weight.Medium), ctx.Measure(time, 12));
            var name = e.Name ?? current?.FriendlyName ?? e.EntityId ?? "";
            ctx.TextMiddle(name, textLeft, cy - 9, 16, Weight.Medium, maxWidth: right - textLeft - rightWidth - 10);
            ctx.TextMiddle(Message(e, current), textLeft, cy + 11, 14, Weight.Regular, t.Soft, maxWidth: right - textLeft - rightWidth - 10);
            ctx.TextMiddle(when, right, cy - 9, 13, Weight.Medium, align: SKTextAlign.Right);
            ctx.TextMiddle(time, right, cy + 11, 12, Weight.Regular, t.Soft, SKTextAlign.Right);
            if (i < entries.Count - 1) ctx.Line(textLeft, y + Row, right, y + Row, t.Wash, 1);
            y += Row;
        }
    }

    /// <summary>HA's logbook wording for a state change ("opened", "detected motion", "turned off").</summary>
    public static string Message(LogbookEntry e, EntityState? current)
    {
        if (!string.IsNullOrEmpty(e.Message)) return e.Message!;
        var state = e.State ?? "";
        if (state is "unavailable") return "became unavailable";
        if (state is "unknown") return "became unknown";
        var domain = (e.EntityId ?? "").Split('.')[0];
        var on = state == "on";
        if (domain == "binary_sensor" && state is "on" or "off")
            return current?.GetString("device_class") switch
            {
                "door" or "window" or "garage_door" or "opening" => on ? "opened" : "closed",
                "motion" => on ? "detected motion" : "cleared (no motion detected)",
                "occupancy" or "presence" => on ? "detected occupancy" : "cleared",
                "moisture" => on ? "detected moisture" : "cleared (no moisture detected)",
                "smoke" => on ? "detected smoke" : "cleared (no smoke detected)",
                "battery" => on ? "is low" : "is normal",
                "lock" => on ? "is unlocked" : "is locked",
                "connectivity" => on ? "is connected" : "is disconnected",
                _ => on ? "turned on" : "turned off",
            };
        return (domain, state) switch
        {
            (_, "on") => "turned on",
            (_, "off") => "turned off",
            ("person" or "device_tracker", "home") => "arrived home",
            ("person" or "device_tracker", "not_home") => "left home",
            ("lock", "locked" or "unlocked") => "was " + state,
            ("cover", "open" or "closed") => "was " + (state == "open" ? "opened" : "closed"),
            _ => "changed to " + StateFormatter.Value(new EntityState { EntityId = e.EntityId ?? "x.x", State = state }),
        };
    }
}
