using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: history-graph</c>, drawn like HA's: numeric entities as stepped line charts (one chart per
/// unit, lines told apart by style), thermostats as their own chart (current temperature and targets,
/// heating shaded grey and cooling hatched), anything else as on/off timelines, over
/// <c>hours_to_show</c> (default 24).
/// </summary>
public sealed class HistoryGraphCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, LegendRow = 24, PlotHeight = 130, AxisLabels = 22, TimelineRow = 44, BlockGap = 12;

    private readonly List<EntityRef> _entities = config.Arr("entities").Select(EntityRef.Parse).Where(e => e.EntityId is not null).ToList();

    private double Hours => Math.Clamp(Config.Num("hours_to_show") ?? 24, 0.05, 24 * 14);
    private string? Title => Config.Str("title");

    private static bool IsThermostat(string id) =>
        id.StartsWith("climate.", StringComparison.Ordinal) || id.StartsWith("water_heater.", StringComparison.Ordinal);

    public override IEnumerable<DataNeed> Needs
    {
        get
        {
            var plain = _entities.Select(e => e.EntityId!).Where(id => !IsThermostat(id)).ToList();
            var thermostats = _entities.Select(e => e.EntityId!).Where(IsThermostat).ToList();
            if (plain.Count > 0) yield return new HistoryNeed(plain, Hours);
            if (thermostats.Count > 0) yield return new HistoryNeed(thermostats, Hours, WithAttributes: true);
        }
    }

    /// <summary>A thermostat's lines: current temperature, then its target(s), as HA plots them.</summary>
    private static List<(string Label, string Attribute)> ThermostatSeries(EntityState? s, IReadOnlyList<HistoryPoint>? history)
    {
        bool Has(string attribute) => s?.GetNumber(attribute) is not null || history?.Any(p => p.Number(attribute) is not null) == true;
        var series = new List<(string, string)> { ("Current temperature", "current_temperature") };
        if (Has("temperature")) series.Add(("Target temperature", "temperature"));
        if (Has("target_temp_high")) series.Add(("Target high", "target_temp_high"));
        if (Has("target_temp_low")) series.Add(("Target low", "target_temp_low"));
        return series.Where(x => Has(x.Item2)).ToList();
    }

    private (List<IGrouping<string, EntityRef>> Charts, List<EntityRef> Thermostats, List<EntityRef> Timelines) Split(RenderContext ctx)
    {
        bool IsNumeric(EntityRef e) => ctx.State(e.EntityId) is { } s && (s.NumericState is not null || s.Unit is not null);
        var thermostats = _entities.Where(e => IsThermostat(e.EntityId!)).ToList();
        var rest = _entities.Except(thermostats).ToList();
        var charts = rest.Where(IsNumeric).GroupBy(e => ctx.State(e.EntityId)!.Unit ?? "").ToList();
        return (charts, thermostats, rest.Where(e => !IsNumeric(e)).ToList());
    }

    public override float Measure(RenderContext ctx, float width)
    {
        var (charts, thermostats, timelines) = Split(ctx);
        var thermostatRows = thermostats.Sum(e => 1 + ThermostatSeries(ctx.State(e.EntityId), ctx.Data.History(e.EntityId!)).Count);
        var blocks = charts.Sum(g => g.Count() * LegendRow + PlotHeight + AxisLabels)
            + thermostats.Count * (PlotHeight + AxisLabels) + thermostatRows * LegendRow
            + timelines.Count * TimelineRow
            + Math.Max(0, charts.Count + thermostats.Count + (timelines.Count > 0 ? 1 : 0) - 1) * BlockGap;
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
        if (_entities.Any(e => ctx.Data.History(e.EntityId!) is null))
        {
            ctx.TextMiddle("Loading history…", left, y + 20, 15, Weight.Regular, t.Soft);
            return;
        }

        var (charts, thermostats, timelines) = Split(ctx);
        // Charts in the order their first entity is listed, as HA does; timelines last.
        int Order(EntityRef e) => _entities.IndexOf(e);
        var blocks = charts.Select(g => (Order: g.Min(Order), Group: (IGrouping<string, EntityRef>?)g, Thermostat: (EntityRef?)null))
            .Concat(thermostats.Select(e => (Order: Order(e), Group: (IGrouping<string, EntityRef>?)null, Thermostat: (EntityRef?)e)))
            .OrderBy(b => b.Order).ToList();
        foreach (var block in blocks)
        {
            if (block.Thermostat is { } thermostat) y = DrawThermostat(ctx, thermostat, left, right, y, start, end);
            else y = DrawGroup(ctx, block.Group!, left, right, y, start, end);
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

    /// <summary>A chart of numeric entities sharing a unit. Returns the y below it.</summary>
    private float DrawGroup(RenderContext ctx, IGrouping<string, EntityRef> group, float left, float right, float y, DateTimeOffset start, DateTimeOffset end)
    {
        {
            var series = new List<Chart.Series>();
            var style = 0;
            foreach (var e in group)
            {
                var state = ctx.State(e.EntityId);
                LegendLine(ctx, left, right, y + LegendRow / 2, group.Count() > 1 ? style : null, e.DisplayName(state),
                    state is null ? "—" : StateFormatter.Value(state));
                series.Add(new Chart.Series(e.DisplayName(state), Chart.Numeric(ctx.Data.History(e.EntityId!), state, start, end), style++));
                y += LegendRow;
            }
            Chart.DrawLines(ctx, new SKRect(left, y + 6, right, y + PlotHeight), series, start, end, labels: true, unit: group.Key, stepped: true);
            return y + PlotHeight + AxisLabels + BlockGap;
        }
    }

    /// <summary>A thermostat's chart: current temperature and targets, heating shaded. Returns the y below it.</summary>
    private float DrawThermostat(RenderContext ctx, EntityRef e, float left, float right, float y, DateTimeOffset start, DateTimeOffset end)
    {
        var t = ctx.Theme;
        {
            var state = ctx.State(e.EntityId);
            var history = ctx.Data.History(e.EntityId!);
            // Header: the thermostat and what it's doing now.
            var now = state is null ? "—" : state.GetString("hvac_action") is { } action ? StateFormatter.Titleize(action) : StateFormatter.Value(state);
            ctx.TextMiddle(e.DisplayName(state), left, y + LegendRow / 2, 15, Weight.Medium, maxWidth: right - left - 120);
            ctx.TextMiddle(now, right, y + LegendRow / 2, 15, Weight.Bold, align: SKTextAlign.Right);
            y += LegendRow;

            var lines = ThermostatSeries(state, history);
            var series = new List<Chart.Series>();
            for (var i = 0; i < lines.Count; i++)
            {
                var (label, attribute) = lines[i];
                var current = state?.GetNumber(attribute);
                LegendLine(ctx, left, right, y + LegendRow / 2, i, label, current is { } c ? StateFormatter.Number(c) + "°" : "—");
                series.Add(new Chart.Series(label, Chart.Numeric(history, state, start, end, p => p.Number(attribute), s => s.GetNumber(attribute)), i));
                y += LegendRow;
            }
            var shades = Chart.Shades(history, start, end, p => p.Text("hvac_action") switch { "heating" => false, "cooling" => true, _ => null });
            Chart.DrawLines(ctx, new SKRect(left, y + 6, right, y + PlotHeight), series, start, end, labels: true, unit: "°", stepped: true, shades: shades);
            return y + PlotHeight + AxisLabels + BlockGap;
        }
    }

    /// <summary>One legend row: line-style sample (when several lines share a chart), name, current value.</summary>
    private static void LegendLine(RenderContext ctx, float left, float right, float cy, int? style, string name, string value)
    {
        if (style is { } s) Chart.DrawLegendSwatch(ctx, left, cy, s);
        var nameLeft = left + (style is null ? 0 : 30);
        ctx.TextMiddle(value, right, cy, 15, Weight.Bold, align: SKTextAlign.Right);
        ctx.TextMiddle(name, nameLeft, cy, 15, Weight.Regular, maxWidth: right - nameLeft - ctx.Measure(value, 15, Weight.Bold) - 12);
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
