using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: history-graph</c>: numeric entities as line charts (one chart per unit, lines told
/// apart by style), anything else as on/off timelines, over <c>hours_to_show</c> (default 24).
/// </summary>
public sealed class HistoryGraphCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, LegendRow = 24, PlotHeight = 130, AxisLabels = 22, TimelineRow = 44, BlockGap = 12;

    private readonly List<EntityRef> _entities = config.Arr("entities").Select(EntityRef.Parse).Where(e => e.EntityId is not null).ToList();

    private double Hours => Math.Clamp(Config.Num("hours_to_show") ?? 24, 0.05, 24 * 14);
    private string? Title => Config.Str("title");

    public override IEnumerable<DataNeed> Needs =>
        _entities.Count == 0 ? [] : [new HistoryNeed(_entities.Select(e => e.EntityId!).ToList(), Hours)];

    /// <summary>Numeric entities grouped by unit (one chart each), then the rest as timelines.</summary>
    private (List<IGrouping<string, EntityRef>> Charts, List<EntityRef> Timelines) Split(RenderContext ctx)
    {
        bool IsNumeric(EntityRef e) => ctx.State(e.EntityId) is { } s && (s.NumericState is not null || s.Unit is not null);
        var charts = _entities.Where(IsNumeric).GroupBy(e => ctx.State(e.EntityId)!.Unit ?? "").ToList();
        return (charts, _entities.Where(e => !IsNumeric(e)).ToList());
    }

    public override float Measure(RenderContext ctx, float width)
    {
        var (charts, timelines) = Split(ctx);
        var blocks = charts.Sum(g => g.Count() * LegendRow + PlotHeight + AxisLabels) + timelines.Count * TimelineRow
            + Math.Max(0, charts.Count + (timelines.Count > 0 ? 1 : 0) - 1) * BlockGap;
        return ctx.Theme.Pad * 2 + (Title is null ? 0 : TitleHeight) + Math.Max(blocks, 40);
    }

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

        var end = ctx.Now;
        var start = end.AddHours(-Hours);
        var loaded = _entities.All(e => ctx.Data.History(e.EntityId!) is not null);
        if (!loaded)
        {
            ctx.TextMiddle("Loading history…", left, y + 20, 15, Weight.Regular, t.Soft);
            return;
        }

        var (charts, timelines) = Split(ctx);
        foreach (var group in charts)
        {
            var series = new List<Chart.Series>();
            var style = 0;
            foreach (var e in group)
            {
                var state = ctx.State(e.EntityId);
                var cy = y + LegendRow / 2;
                if (group.Count() > 1) Chart.DrawLegendSwatch(ctx, left, cy, style);
                var nameLeft = left + (group.Count() > 1 ? 30 : 0);
                var value = state is null ? "—" : StateFormatter.Value(state);
                ctx.TextMiddle(value, right, cy, 15, Weight.Bold, align: SKTextAlign.Right);
                ctx.TextMiddle(e.DisplayName(state), nameLeft, cy, 15, Weight.Regular,
                    maxWidth: right - nameLeft - ctx.Measure(value, 15, Weight.Bold) - 12);
                series.Add(new Chart.Series(e.DisplayName(state), Chart.Numeric(ctx.Data.History(e.EntityId!), state, start, end), style++));
                y += LegendRow;
            }
            Chart.DrawLines(ctx, new SKRect(left, y + 6, right, y + PlotHeight), series, start, end, labels: true, unit: group.Key);
            y += PlotHeight + AxisLabels + BlockGap;
        }

        foreach (var e in timelines)
        {
            var state = ctx.State(e.EntityId);
            ctx.TextMiddle(e.DisplayName(state), left, y + 10, 15, Weight.Regular, maxWidth: right - left - 80);
            ctx.TextMiddle(state is null ? "—" : StateFormatter.Value(state), right, y + 10, 15, Weight.Bold, align: SKTextAlign.Right);
            Chart.DrawTimeline(ctx, new SKRect(left, y + 22, right, y + 36), e.EntityId!, ctx.Data.History(e.EntityId!), state, start, end);
            y += TimelineRow;
        }
    }
}

/// <summary>
/// <c>custom:mini-graph-card</c>: name and icon, the first entity's value large, and a line graph
/// of all its entities underneath (told apart by line style). Reads <c>name</c>, <c>icon</c>,
/// <c>hours_to_show</c> and <c>show</c> (<c>name</c>, <c>icon</c>, <c>state</c>, <c>graph</c>).
/// </summary>
public sealed class MiniGraphCard(JsonElement config) : Card(config)
{
    private const float HeaderHeight = 34, ValueHeight = 60, GraphHeight = 84;

    private readonly List<EntityRef> _entities = config.Arr("entities").Select(EntityRef.Parse)
        .Concat(config.Str("entity") is { } single ? [new EntityRef(single, null, null, default)] : [])
        .Where(e => e.EntityId is not null).ToList();

    private double Hours => Math.Clamp(Config.Num("hours_to_show") ?? 24, 0.05, 24 * 14);
    private bool Show(string what) => Config.Obj("show").Bool(what) ?? true;

    public override int DefaultGridColumns => 6;

    public override IEnumerable<DataNeed> Needs =>
        _entities.Count == 0 || !Show("graph") ? [] : [new HistoryNeed(_entities.Select(e => e.EntityId!).ToList(), Hours)];

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 + HeaderHeight + (Show("state") ? ValueHeight : 0) + (Show("graph") ? GraphHeight : 0);

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        if (_entities.Count == 0) return;
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var main = ctx.State(_entities[0].EntityId);
        var y = rect.Top + t.Pad;

        var nameLeft = left;
        if (Show("icon") && ctx.Icon(EntityIcons.For(main, Config.Str("icon")), left + 12, y + HeaderHeight / 2, 24, t.Soft)) nameLeft += 32;
        if (Show("name"))
            ctx.TextMiddle(Config.Str("name") ?? _entities[0].DisplayName(main), nameLeft, y + HeaderHeight / 2, 16, Weight.Medium, t.Soft,
                maxWidth: right - nameLeft);
        y += HeaderHeight;

        if (Show("state"))
        {
            var value = main?.NumericState is { } n ? StateFormatter.Number(n) : main is null ? "—" : StateFormatter.Value(main);
            ctx.Text(value, left, y + 44, 42, Weight.Bold, maxWidth: right - left);
            if (main?.NumericState is not null && (Config.Str("unit") ?? main.Unit) is { } unit)
                ctx.Text(unit, left + ctx.Measure(value, 42, Weight.Bold) + 6, y + 44, 20, Weight.Medium, t.Soft);
            y += ValueHeight;
        }

        if (Show("graph"))
        {
            var end = ctx.Now;
            var start = end.AddHours(-Hours);
            var plot = new SKRect(left, y + 4, right, rect.Bottom - t.Pad);
            if (_entities.Any(e => ctx.Data.History(e.EntityId!) is null))
            {
                ctx.TextMiddle("Loading history…", plot.MidX, plot.MidY, 14, Weight.Regular, t.Soft, SKTextAlign.Center);
                return;
            }
            var series = _entities.Select((e, i) =>
                new Chart.Series(e.DisplayName(ctx.State(e.EntityId)), Chart.Numeric(ctx.Data.History(e.EntityId!), ctx.State(e.EntityId), start, end), i))
                .ToList();
            Chart.DrawLines(ctx, plot, series, start, end, labels: false, bounds: Chart.Bounds.From(Config));
        }
        if (main is not null) ctx.AddHit(rect, main.EntityId, ResolveTap(Config, main));
    }
}
