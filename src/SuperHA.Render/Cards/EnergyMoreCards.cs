using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>Drawing shared by the hourly energy graphs, the devices graphs and the sources table.</summary>
public static class EnergyChart
{
    public const float TitleHeight = 44, LegendRow = 24, ChartHeight = 170, AxisHeight = 22;

    /// <summary>
    /// Fills that stay apart on e-ink, for series that have no meaning of their own (devices, meters):
    /// black, hatched, grey, cross-hatched, light grey, outlined.
    /// </summary>
    public const int PatternCount = 6;

    public static void Pattern(RenderContext ctx, SKRect rect, int pattern)
    {
        if (rect.Width < 0.5f || rect.Height < 0.5f) return;
        var t = ctx.Theme;
        switch (pattern % PatternCount)
        {
            case 0: ctx.Fill(rect, t.Ink); break;
            case 1: Hatch(ctx, rect, cross: false); break;
            case 2: ctx.Fill(rect, t.Rule); break;
            case 3: Hatch(ctx, rect, cross: true); break;
            case 4: ctx.Fill(rect, t.Wash); break;
            default:
                ctx.Fill(rect, t.Paper);
                ctx.Stroke(rect, t.Ink, 1.5f);
                break;
        }
    }

    private static void Hatch(RenderContext ctx, SKRect rect, bool cross)
    {
        var t = ctx.Theme;
        ctx.Fill(rect, t.Paper);
        ctx.Canvas.Save();
        ctx.Canvas.ClipRect(rect);
        for (var x = rect.Left - rect.Height; x < rect.Right; x += 6)
        {
            ctx.Line(x, rect.Bottom, x + rect.Height, rect.Top, t.Ink, 1.5f);
            if (cross) ctx.Line(x, rect.Top, x + rect.Height, rect.Bottom, t.Ink, 1.5f);
        }
        ctx.Canvas.Restore();
        ctx.Stroke(rect, t.Ink, 1);
    }

    /// <summary>Solar: light grey with a thin outline, so a bar is visible even where it's short.</summary>
    public static void SolarFill(RenderContext ctx, SKRect rect)
    {
        if (rect.Width < 0.5f || rect.Height < 0.5f) return;
        ctx.Fill(rect, ctx.Theme.Wash);
        ctx.Stroke(rect, ctx.Theme.Ink, 1);
    }

    /// <summary>A legend entry: its swatch is drawn by <c>Swatch(x, cy)</c> in the first 14 units.</summary>
    public sealed record LegendItem(Action<RenderContext, float, float> Swatch, string Text);

    public static LegendItem PatternItem(int pattern, string text) =>
        new((c, x, cy) => Pattern(c, new SKRect(x, cy - 7, x + 14, cy + 7), pattern), text);

    public static int LegendLines(RenderContext ctx, IReadOnlyList<LegendItem> items, float width)
    {
        var lines = 1;
        var x = 0f;
        foreach (var item in items)
        {
            var w = 20 + ctx.Measure(item.Text, 13, Weight.Medium) + 16;
            if (x > 0 && x + w > width) { lines++; x = 0; }
            x += w;
        }
        return lines;
    }

    /// <summary>Draws the legend from <paramref name="y"/>; returns the y below it.</summary>
    public static float Legend(RenderContext ctx, IReadOnlyList<LegendItem> items, float left, float right, float y)
    {
        var x = left;
        var cy = y + 12;
        foreach (var item in items)
        {
            var w = 20 + ctx.Measure(item.Text, 13, Weight.Medium) + 16;
            if (x > left && x + w > right) { x = left; cy += LegendRow; }
            item.Swatch(ctx, x, cy);
            ctx.TextMiddle(item.Text, x + 20, cy, 13, Weight.Medium, maxWidth: right - x - 20);
            x += w;
        }
        return cy + LegendRow - 6;
    }

    /// <summary>
    /// Today's 24 hours as stacked bars (each stack drawn by its own fill), with an optional dashed
    /// line on top (a forecast), the largest value at the top left and the hours underneath.
    /// </summary>
    public static void HourlyBars(RenderContext ctx, SKRect area, IReadOnlyList<(double[] Hours, Action<RenderContext, SKRect> Fill)> stacks,
        string unit, double[]? line = null)
    {
        var t = ctx.Theme;
        var max = Enumerable.Range(0, 24).Select(h => stacks.Sum(s => Math.Max(0, s.Hours[h]))).DefaultIfEmpty(0).Max();
        if (line is not null) max = Math.Max(max, line.Max());
        max = Math.Max(max, 0.01);
        var label = Amount(max, unit);
        var gutter = ctx.Measure(label, 12, Weight.Medium) + 8;
        var plot = new SKRect(area.Left + gutter, area.Top, area.Right, area.Bottom - AxisHeight);
        ctx.TextMiddle(label, area.Left, plot.Top + 6, 12, Weight.Medium, t.Soft);
        ctx.TextMiddle("0", area.Left, plot.Bottom - 6, 12, Weight.Medium, t.Soft);
        ctx.Line(plot.Left, plot.Top, plot.Right, plot.Top, t.Rule, 1);

        var slot = plot.Width / 24;
        var bar = Math.Max(2, slot - 3);
        var scale = plot.Height / (float)max;
        for (var h = 0; h < 24; h++)
        {
            var x = plot.Left + h * slot + (slot - bar) / 2;
            var top = plot.Bottom;
            foreach (var (hours, fill) in stacks)
            {
                var height = (float)Math.Max(0, hours[h]) * scale;
                if (height < 0.5f) continue;
                fill(ctx, new SKRect(x, top - height, x + bar, top));
                top -= height;
            }
        }
        if (line is not null)
        {
            using var builder = new SKPathBuilder();
            var started = false;
            for (var h = 0; h < 24; h++)
            {
                var point = new SKPoint(plot.Left + h * slot + slot / 2, plot.Bottom - (float)line[h] * scale);
                if (!started) { builder.MoveTo(point); started = true; } else builder.LineTo(point);
            }
            using var path = builder.Detach();
            using var paint = Chart.LinePaint(t.Ink, 1, 2.5f);
            ctx.Canvas.DrawPath(path, paint);
        }
        ctx.Line(plot.Left, plot.Bottom, plot.Right, plot.Bottom, t.Ink, 1.5f);
        foreach (var h in (int[])[0, 6, 12, 18])
            ctx.TextMiddle(h.ToString("00", CultureInfo.InvariantCulture), plot.Left + h * slot + slot / 2, plot.Bottom + 12, 12, Weight.Regular,
                t.Soft, SKTextAlign.Center);
        ctx.TextMiddle("24", plot.Right, plot.Bottom + 12, 12, Weight.Regular, t.Soft, SKTextAlign.Right);
    }

    /// <summary>"3.2 m³", "45 L", "1.25 kWh".</summary>
    public static string Amount(double value, string unit)
    {
        if (unit == "kWh") return EnergyDraw.Kwh(value);
        var text = Math.Abs(value) >= 100 ? value.ToString("0", CultureInfo.CurrentCulture)
            : Math.Abs(value) >= 10 ? value.ToString("0.#", CultureInfo.CurrentCulture)
            : value.ToString("0.##", CultureInfo.CurrentCulture);
        return unit.Length == 0 ? text : $"{text} {unit}";
    }

    /// <summary>"$1.23", "€0.85", "1.23 SEK".</summary>
    public static string Money(double value, string? currency)
    {
        var symbol = currency switch
        {
            "USD" or "CAD" or "AUD" or "NZD" => "$",
            "EUR" => "€",
            "GBP" => "£",
            "JPY" => "¥",
            "INR" => "₹",
            _ => null,
        };
        var amount = Math.Abs(value).ToString("0.00", CultureInfo.CurrentCulture);
        var sign = value < -0.004 ? "−" : "";
        return symbol is not null ? $"{sign}{symbol}{amount}" : $"{sign}{amount}{(currency is null ? "" : " " + currency)}";
    }

    /// <summary>A statistic's unit (from its entity), or <paramref name="fallback"/>.</summary>
    public static string UnitOf(RenderContext ctx, string statistic, string fallback) => ctx.State(statistic)?.Unit ?? fallback;

    public static string NameOf(RenderContext ctx, string statistic) => ctx.State(statistic)?.FriendlyName ?? statistic;

    /// <summary>Title, if any; returns the y below it.</summary>
    public static float Title(RenderContext ctx, JsonElement config, float left, float right, float y)
    {
        if (config.Str("title") is not { } title) return y;
        ctx.TextMiddle(title, left, y + 14, 22, Weight.Bold, maxWidth: right - left);
        return y + TitleHeight;
    }

    public static float TitleSpace(JsonElement config) => config.Str("title") is null ? 0 : TitleHeight;

    /// <summary>A short explanation centred in <paramref name="area"/>, wrapped onto up to three lines.</summary>
    public static void Message(RenderContext ctx, SKRect area, string text)
    {
        var lines = ctx.Wrap(text, 15, Weight.Regular, area.Width - 16).Take(3).ToList();
        var y = area.MidY - (lines.Count - 1) * 10;
        foreach (var line in lines)
        {
            ctx.TextMiddle(line, area.MidX, y, 15, Weight.Regular, ctx.Theme.Soft, SKTextAlign.Center, area.Width - 16);
            y += 20;
        }
    }

    /// <summary>Height of the body when there's only a message to show (e.g. no gas set up).</summary>
    public const float MessageHeight = 64;
}

/// <summary>
/// A card of today's hourly bars with a legend above: the solar, gas and water graphs share this.
/// Subclasses say what the legend and stacks are.
/// </summary>
public abstract class EnergyHourlyCard(JsonElement config) : Card(config)
{
    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    /// <summary>Why there's nothing to draw (no such source set up), or null.</summary>
    protected abstract string? Missing(EnergyState energy);

    protected abstract List<EnergyChart.LegendItem> Legend(RenderContext ctx, EnergyState energy);

    protected abstract List<(double[] Hours, Action<RenderContext, SKRect> Fill)> Stacks(RenderContext ctx, EnergyState energy);

    protected abstract string Unit(RenderContext ctx, EnergyState energy);

    protected virtual double[]? Line(EnergyState energy) => null;

    public override float Measure(RenderContext ctx, float width)
    {
        // A source that isn't set up is said in a line or two, not a whole empty chart.
        if (ctx.Data.Energy is { Day: not null } m && Missing(m) is not null)
            return ctx.Theme.Pad * 2 + EnergyChart.TitleSpace(Config) + EnergyChart.MessageHeight;
        var lines = ctx.Data.Energy is { Day: not null } e
            ? EnergyChart.LegendLines(ctx, Legend(ctx, e), width - 2 * ctx.Theme.Pad) : 1;
        return ctx.Theme.Pad * 2 + EnergyChart.TitleSpace(Config) + lines * EnergyChart.LegendRow + 6 + EnergyChart.ChartHeight + EnergyChart.AxisHeight;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = EnergyChart.Title(ctx, Config, left, right, rect.Top + t.Pad);
        var body = new SKRect(left, y, right, rect.Bottom - t.Pad);
        if (!EnergyDraw.Ready(ctx, body, out _)) return;
        var energy = ctx.Data.Energy!;
        if (Missing(energy) is { } why)
        {
            EnergyChart.Message(ctx, body, why);
            return;
        }
        y = EnergyChart.Legend(ctx, Legend(ctx, energy), left, right, y);
        EnergyChart.HourlyBars(ctx, new SKRect(left, y + 6, right, rect.Bottom - t.Pad), Stacks(ctx, energy), Unit(ctx, energy), Line(energy));
    }

    protected static double[] SumHours(EnergyDay day, IEnumerable<string> statistics)
    {
        var sum = new double[24];
        foreach (var s in statistics)
        {
            var hours = day.HoursOf(s);
            for (var h = 0; h < 24; h++) sum[h] += hours[h];
        }
        return sum;
    }
}

/// <summary><c>type: energy-solar-graph</c>: solar production per hour, with the forecast (if HA has one) as a dashed line.</summary>
public sealed class EnergySolarGraphCard(JsonElement config) : EnergyHourlyCard(config)
{
    protected override string? Missing(EnergyState energy) => energy.Prefs.Solar.Count == 0 ? "No solar set up in HA's energy dashboard" : null;

    protected override List<EnergyChart.LegendItem> Legend(RenderContext ctx, EnergyState energy)
    {
        var items = new List<EnergyChart.LegendItem>
        {
            new((c, x, cy) => EnergyChart.SolarFill(c, new SKRect(x, cy - 7, x + 14, cy + 7)), $"Produced {EnergyDraw.Kwh(energy.Day!.Solar)}"),
        };
        if (energy.SolarForecast is { } forecast)
            items.Add(new((c, x, cy) => { using var p = Chart.LinePaint(c.Theme.Ink, 1, 2.5f); c.Canvas.DrawLine(x - 2, cy, x + 16, cy, p); },
                $"Forecast {EnergyDraw.Kwh(forecast.Sum())}"));
        return items;
    }

    protected override List<(double[] Hours, Action<RenderContext, SKRect> Fill)> Stacks(RenderContext ctx, EnergyState energy) =>
        [(SumHours(energy.Day!, energy.Prefs.Solar), EnergyChart.SolarFill)];

    protected override string Unit(RenderContext ctx, EnergyState energy) => "kWh";

    protected override double[]? Line(EnergyState energy) => energy.SolarForecast;
}

/// <summary>Gas or water: one stack per meter (told apart by fill), with each meter's total and cost in the legend.</summary>
public abstract class EnergyMeterGraphCard(JsonElement config) : EnergyHourlyCard(config)
{
    protected abstract IReadOnlyList<string> Meters(EnergyPrefs prefs);
    protected abstract string Kind { get; }
    protected abstract string DefaultUnit { get; }

    protected override string? Missing(EnergyState energy) => Meters(energy.Prefs).Count == 0 ? $"No {Kind} set up in HA's energy dashboard" : null;

    protected override string Unit(RenderContext ctx, EnergyState energy) => EnergyChart.UnitOf(ctx, Meters(energy.Prefs)[0], DefaultUnit);

    protected override List<EnergyChart.LegendItem> Legend(RenderContext ctx, EnergyState energy)
    {
        var meters = Meters(energy.Prefs);
        return meters.Select((m, i) =>
        {
            var text = (meters.Count > 1 ? EnergyChart.NameOf(ctx, m) + " " : StateFormatter.Titleize(Kind) + " ")
                       + EnergyChart.Amount(energy.Day!.TotalOf(m), EnergyChart.UnitOf(ctx, m, DefaultUnit));
            if (energy.CostOf(m) is { } cost) text += " · " + EnergyChart.Money(cost, energy.Currency);
            return EnergyChart.PatternItem(i, text);
        }).ToList();
    }

    protected override List<(double[] Hours, Action<RenderContext, SKRect> Fill)> Stacks(RenderContext ctx, EnergyState energy) =>
        Meters(energy.Prefs).Select((m, i) => (energy.Day!.HoursOf(m), (Action<RenderContext, SKRect>)((c, r) => EnergyChart.Pattern(c, r, i)))).ToList();
}

/// <summary><c>type: energy-gas-graph</c>: gas used per hour today.</summary>
public sealed class EnergyGasGraphCard(JsonElement config) : EnergyMeterGraphCard(config)
{
    protected override IReadOnlyList<string> Meters(EnergyPrefs prefs) => prefs.Gas;
    protected override string Kind => "gas";
    protected override string DefaultUnit => "m³";
}

/// <summary><c>type: energy-water-graph</c>: water used per hour today.</summary>
public sealed class EnergyWaterGraphCard(JsonElement config) : EnergyMeterGraphCard(config)
{
    protected override IReadOnlyList<string> Meters(EnergyPrefs prefs) => prefs.Water;
    protected override string Kind => "water";
    protected override string DefaultUnit => "L";
}

/// <summary><c>type: energy-devices-graph</c>: each tracked device's energy today as a bar, biggest first (<c>max_devices</c> caps the list).</summary>
public sealed class EnergyDevicesGraphCard(JsonElement config) : Card(config)
{
    private const float Row = 28;

    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    private List<(EnergyDevice Device, double Kwh)> Devices(EnergyDay day)
    {
        var list = day.Devices.OrderByDescending(d => d.Kwh).ToList();
        return Config.Num("max_devices") is { } max and >= 1 ? list.Take((int)max).ToList() : list;
    }

    public override float Measure(RenderContext ctx, float width)
    {
        var rows = ctx.Data.Energy?.Day is { } day ? Math.Max(1, Devices(day).Count) : 1;
        return ctx.Theme.Pad * 2 + EnergyChart.TitleSpace(Config) + rows * Row;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = EnergyChart.Title(ctx, Config, left, right, rect.Top + t.Pad);
        var body = new SKRect(left, y, right, rect.Bottom - t.Pad);
        if (!EnergyDraw.Ready(ctx, body, out var day)) return;
        var devices = Devices(day);
        if (devices.Count == 0)
        {
            EnergyChart.Message(ctx, body, "No devices tracked in HA's energy dashboard");
            return;
        }
        var valueWidth = devices.Max(d => ctx.Measure(EnergyDraw.Kwh(d.Kwh), 13, Weight.Bold)) + 8;
        // The name column is as wide as the longest name, between a third and a half of the card.
        var nameWidth = Math.Clamp(devices.Max(d => ctx.Measure(EnergyDraw.DeviceName(ctx, d.Device), 14)) + 4, (right - left) * 0.33f, (right - left) * 0.5f);
        var barLeft = left + nameWidth + 8;
        var barRight = right - valueWidth;
        var max = Math.Max(devices[0].Kwh, 0.001);
        foreach (var (device, kwh) in devices)
        {
            var cy = y + Row / 2;
            var name = EnergyDraw.DeviceName(ctx, device);
            ctx.TextMiddle(name, left, cy, 14, device.IncludedIn is null ? Weight.Regular : Weight.Regular, device.IncludedIn is null ? t.Ink : t.Soft,
                maxWidth: nameWidth);
            var width = (float)(kwh / max) * (barRight - barLeft);
            if (width > 0.5f) ctx.Fill(new SKRect(barLeft, cy - 8, barLeft + Math.Max(2, width), cy + 8), device.IncludedIn is null ? t.Ink : t.Rule, 2);
            ctx.TextMiddle(EnergyDraw.Kwh(kwh), right, cy, 13, Weight.Bold, align: SKTextAlign.Right);
            y += Row;
        }
    }
}

/// <summary>
/// <c>type: energy-devices-detail-graph</c>: today's use per hour, split by device. The biggest devices
/// get their own fill (black, hatched, grey, cross-hatched), the rest are "Other devices" (light grey)
/// and what no device accounts for is "Untracked" (outlined).
/// </summary>
public sealed class EnergyDevicesDetailCard(JsonElement config) : EnergyHourlyCard(config)
{
    private int Shown => (int)Math.Clamp(Config.Num("max_devices") ?? 4, 1, 4);

    protected override string? Missing(EnergyState energy) => energy.Prefs.Devices.Count == 0 ? "No devices tracked in HA's energy dashboard" : null;

    protected override string Unit(RenderContext ctx, EnergyState energy) => "kWh";

    private (List<(EnergyDevice Device, double Kwh)> Top, List<(EnergyDevice Device, double Kwh)> Others) Split(EnergyDay day)
    {
        var all = day.TopLevelDevices.Where(d => d.Kwh > 0.0005).ToList();
        return (all.Take(Shown).ToList(), all.Skip(Shown).ToList());
    }

    private static double[] Untracked(EnergyDay day)
    {
        var tracked = SumHours(day, day.TopLevelDevices.Select(d => d.Device.Statistic));
        return Enumerable.Range(0, 24).Select(h => Math.Max(0, day.Hours[h].Consumption - tracked[h])).ToArray();
    }

    protected override List<EnergyChart.LegendItem> Legend(RenderContext ctx, EnergyState energy)
    {
        var day = energy.Day!;
        var (top, rest) = Split(day);
        var items = top.Select((d, i) => EnergyChart.PatternItem(i, $"{EnergyDraw.DeviceName(ctx, d.Device)} {EnergyDraw.Kwh(d.Kwh)}")).ToList();
        if (rest.Count == 1) items.Add(EnergyChart.PatternItem(4, $"{EnergyDraw.DeviceName(ctx, rest[0].Device)} {EnergyDraw.Kwh(rest[0].Kwh)}"));
        else if (rest.Count > 1) items.Add(EnergyChart.PatternItem(4, $"{rest.Count} other devices {EnergyDraw.Kwh(rest.Sum(d => d.Kwh))}"));
        // Hour by hour, as drawn: an hour where devices add up to more than the meter doesn't cancel out another.
        var untracked = Untracked(day).Sum();
        if (untracked > 0.0005) items.Add(EnergyChart.PatternItem(5, $"Untracked {EnergyDraw.Kwh(untracked)}"));
        return items;
    }

    protected override List<(double[] Hours, Action<RenderContext, SKRect> Fill)> Stacks(RenderContext ctx, EnergyState energy)
    {
        var day = energy.Day!;
        var (top, rest) = Split(day);
        var stacks = top.Select((d, i) => (day.HoursOf(d.Device.Statistic), (Action<RenderContext, SKRect>)((c, r) => EnergyChart.Pattern(c, r, i)))).ToList();
        if (rest.Count > 0) stacks.Add((SumHours(day, rest.Select(d => d.Device.Statistic)), (c, r) => EnergyChart.Pattern(c, r, 4)));
        stacks.Add((Untracked(day), (c, r) => EnergyChart.Pattern(c, r, 5)));
        return stacks;
    }
}

/// <summary>
/// <c>type: energy-sources-table</c>: each source's energy today and, where HA prices it, its cost
/// (money back from the grid shown as minus), with the total cost at the bottom.
/// </summary>
public sealed class EnergySourcesTableCard(JsonElement config) : Card(config)
{
    private const float Header = 28, Row = 32, Footer = 38;

    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    /// <param name="Total">A section's total row (drawn bold, with a rule above).</param>
    private sealed record Line(string Icon, string Name, string Amount, double? Cost, bool Total = false);

    /// <summary>
    /// HA's table: each statistic under its own name, by kind (solar, battery, grid, gas, water), the
    /// grid's returned energy and compensation as minus, and a total row for the grid (and for gas or
    /// water when there's more than one meter).
    /// </summary>
    private static List<Line> Lines(RenderContext ctx, EnergyState energy)
    {
        var day = energy.Day!;
        var prefs = energy.Prefs;
        var lines = new List<Line>();
        // The statistic's entity name, as HA shows it; a statistic with no entity (an external one) gets its kind.
        string Name(string stat, string kind) => ctx.State(stat)?.FriendlyName ?? kind;
        foreach (var s in prefs.Solar) lines.Add(new("mdi:solar-power", Name(s, "Solar"), EnergyDraw.Kwh(day.TotalOf(s)), null));
        foreach (var s in prefs.BatteryOut) lines.Add(new("mdi:battery-arrow-down", Name(s, "Battery out"), EnergyDraw.Kwh(day.TotalOf(s)), null));
        foreach (var s in prefs.BatteryIn) lines.Add(new("mdi:battery-arrow-up", Name(s, "Battery in"), "−" + EnergyDraw.Kwh(day.TotalOf(s)), null));

        foreach (var s in prefs.GridIn) lines.Add(new("mdi:transmission-tower-import", Name(s, "From the grid"), EnergyDraw.Kwh(day.TotalOf(s)), energy.CostOf(s)));
        foreach (var s in prefs.GridOut)
            lines.Add(new("mdi:transmission-tower-export", Name(s, "Returned to the grid"), "−" + EnergyDraw.Kwh(day.TotalOf(s)), -energy.CostOf(s)));
        if (prefs.GridIn.Count + prefs.GridOut.Count > 0)
        {
            var net = prefs.GridIn.Sum(day.TotalOf) - prefs.GridOut.Sum(day.TotalOf);
            var costs = prefs.GridIn.Select(energy.CostOf).Concat(prefs.GridOut.Select(s => -energy.CostOf(s))).Where(c => c is not null).ToList();
            lines.Add(new("mdi:transmission-tower", "Grid total", (net < 0 ? "−" : "") + EnergyDraw.Kwh(Math.Abs(net)),
                costs.Count > 0 ? costs.Sum() : null, Total: true));
        }

        void Meters(IReadOnlyList<string> meters, string icon, string kind, string unit)
        {
            foreach (var s in meters)
                lines.Add(new(icon, Name(s, kind), EnergyChart.Amount(day.TotalOf(s), EnergyChart.UnitOf(ctx, s, unit)), energy.CostOf(s)));
            if (meters.Count > 1)
            {
                var costs = meters.Select(energy.CostOf).Where(c => c is not null).ToList();
                lines.Add(new(icon, kind + " total", EnergyChart.Amount(meters.Sum(day.TotalOf), EnergyChart.UnitOf(ctx, meters[0], unit)),
                    costs.Count > 0 ? costs.Sum() : null, Total: true));
            }
        }
        Meters(prefs.Gas, "mdi:fire", "Gas", "m³");
        Meters(prefs.Water, "mdi:water", "Water", "L");
        return lines;
    }

    private static bool ShowsTotalCost(List<Line> lines) =>
        lines.Where(l => l.Cost is not null && !l.Total).Select(l => Kind(l.Icon)).Distinct().Count() > 1;

    private static string Kind(string icon) => icon.StartsWith("mdi:transmission", StringComparison.Ordinal) ? "grid" : icon;

    public override float Measure(RenderContext ctx, float width)
    {
        if (ctx.Data.Energy is not { Day: not null } e) return ctx.Theme.Pad * 2 + EnergyChart.TitleSpace(Config) + 60;
        var lines = Lines(ctx, e);
        return ctx.Theme.Pad * 2 + EnergyChart.TitleSpace(Config) + Header + Math.Max(1, lines.Count) * Row + (ShowsTotalCost(lines) ? Footer : 0);
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = EnergyChart.Title(ctx, Config, left, right, rect.Top + t.Pad);
        var body = new SKRect(left, y, right, rect.Bottom - t.Pad);
        if (!EnergyDraw.Ready(ctx, body, out _)) return;
        var energy = ctx.Data.Energy!;
        var lines = Lines(ctx, energy);
        var costs = lines.Any(l => l.Cost is not null);
        var costRight = right;
        var amountRight = costs ? right - Math.Max(70, lines.Where(l => l.Cost is not null).Max(l => ctx.Measure(EnergyChart.Money(l.Cost!.Value, energy.Currency), 15, Weight.Bold)) + 20) : right;

        ctx.TextMiddle("SOURCE", left, y + 12, 12, Weight.Medium, t.Soft);
        ctx.TextMiddle("ENERGY", amountRight, y + 12, 12, Weight.Medium, t.Soft, SKTextAlign.Right);
        if (costs) ctx.TextMiddle("COST", costRight, y + 12, 12, Weight.Medium, t.Soft, SKTextAlign.Right);
        y += Header;
        foreach (var line in lines)
        {
            ctx.Line(left, y, right, y, line.Total ? t.Rule : t.Wash, line.Total ? 1.5f : 1);
            var cy = y + Row / 2;
            var weight = line.Total ? Weight.Bold : Weight.Regular;
            if (!line.Total) ctx.Icon(line.Icon, left + 11, cy, 20);
            var amountWidth = ctx.Measure(line.Amount, 15, Weight.Medium);
            var nameLeft = line.Total ? left : left + 28;
            ctx.TextMiddle(line.Name, nameLeft, cy, 15, weight, maxWidth: amountRight - amountWidth - nameLeft - 12);
            ctx.TextMiddle(line.Amount, amountRight, cy, 15, line.Total ? Weight.Bold : Weight.Medium, align: SKTextAlign.Right);
            if (line.Cost is { } cost)
                ctx.TextMiddle(EnergyChart.Money(cost, energy.Currency), costRight, cy, 15, line.Total ? Weight.Bold : Weight.Medium, align: SKTextAlign.Right);
            y += Row;
        }
        if (lines.Count == 0)
        {
            ctx.TextMiddle("No sources set up", left, y + Row / 2, 15, Weight.Regular, t.Soft);
            return;
        }
        // An overall total only when costs come from more than one kind (grid and gas): otherwise the grid total says it.
        if (!ShowsTotalCost(lines)) return;
        ctx.Line(left, y, right, y, t.Ink, 1.5f);
        var total = lines.Where(l => !l.Total).Sum(l => l.Cost ?? 0);
        ctx.TextMiddle("Total cost today", left, y + Footer / 2, 15, Weight.Bold);
        ctx.TextMiddle(EnergyChart.Money(total, energy.Currency), costRight, y + Footer / 2, 16, Weight.Bold, align: SKTextAlign.Right);
    }
}

/// <summary>
/// The four energy gauges as half dials: <c>energy-self-sufficiency-gauge</c>, <c>energy-solar-consumed-gauge</c>,
/// <c>energy-carbon-consumed-gauge</c> (needs CO2 Signal) and <c>energy-grid-neutrality-gauge</c>
/// (filled from the middle: right for net returned to the grid, left for net taken from it).
/// </summary>
public sealed class EnergyGaugeCard(JsonElement config) : Card(config)
{
    private const float Stroke = 18;

    public override int DefaultGridColumns => 6;

    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    private static float Radius(float width, float pad) => Math.Min((width - 2 * pad) / 2 - Stroke / 2, 84);

    /// <summary>Room under the dial for a two-line caption and, on the neutrality gauge, its end labels.</summary>
    public override float Measure(RenderContext ctx, float width) => ctx.Theme.Pad + Stroke / 2 + Radius(width, ctx.Theme.Pad) + 72 + ctx.Theme.Pad;

    /// <summary>What the gauge shows: a fraction (0–1), the value text and caption, or why it can't.</summary>
    public sealed record Reading(double Fraction, string Value, string Caption, bool FromMiddle = false);

    public static (Reading? Reading, string? Why) Read(string type, EnergyState energy)
    {
        var day = energy.Day!;
        switch (type)
        {
            case "energy-self-sufficiency-gauge":
            {
                var used = day.Consumption;
                if (used <= 0.001) return (null, "No energy used yet today");
                var share = 1 - Math.Min(day.FromGrid, used) / used;
                return (new Reading(share, $"{share * 100:0} %", "Self-sufficient"), null);
            }
            case "energy-solar-consumed-gauge":
            {
                if (!day.HasSolar) return (null, "No solar set up");
                if (day.Solar <= 0.001) return (null, "No solar produced yet today");
                var share = Math.Clamp((day.Solar - day.ToGrid) / day.Solar, 0, 1);
                return (new Reading(share, $"{share * 100:0} %", "Of solar used at home"), null);
            }
            case "energy-carbon-consumed-gauge":
            {
                if (energy.FossilHours is not { } fossil) return (null, "Needs the CO2 Signal integration");
                var used = day.FromGrid + Math.Max(0, day.Solar - day.ToGrid);
                if (used <= 0.001) return (null, "No energy used yet today");
                var share = Math.Clamp(1 - fossil.Sum() / used, 0, 1);
                return (new Reading(share, $"{share * 100:0} %", "Low-carbon electricity consumed"), null);
            }
            default: // energy-grid-neutrality-gauge
            {
                var range = Math.Max(day.FromGrid, day.ToGrid);
                if (range <= 0.001) return (null, "No grid energy yet today");
                var net = day.ToGrid - day.FromGrid;
                return (new Reading(0.5 + net / (2 * range), EnergyDraw.Kwh(Math.Abs(net)),
                    net >= 0 ? "Net returned to the grid" : "Net taken from the grid", FromMiddle: true), null);
            }
        }
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var r = Radius(rect.Width, t.Pad);
        var cx = rect.MidX;
        var cy = rect.Top + t.Pad + Stroke / 2 + r;
        var oval = new SKRect(cx - r, cy - r, cx + r, cy + r);
        ctx.Arc(oval, 180, 180, t.Wash, Stroke, roundCaps: false);
        var area = new SKRect(rect.Left + t.Pad, rect.Top + t.Pad, rect.Right - t.Pad, rect.Bottom - t.Pad);
        if (!EnergyDraw.Ready(ctx, area, out _)) return;
        var (reading, why) = Read(Type, ctx.Data.Energy!);
        if (reading is null)
        {
            ctx.TextMiddle(why!, cx, cy + 30, 13, Weight.Regular, t.Soft, SKTextAlign.Center, rect.Width - 2 * t.Pad);
            return;
        }
        var f = (float)Math.Clamp(reading.Fraction, 0, 1);
        if (reading.FromMiddle)
        {
            ctx.Arc(oval, 270, (f - 0.5f) * 180, t.Ink, Stroke, roundCaps: false);
            ctx.Line(cx, cy - r - Stroke / 2 - 4, cx, cy - r + Stroke / 2 + 4, t.Ink, 2);
        }
        else ctx.Arc(oval, 180, 180 * f, t.Ink, Stroke, roundCaps: false);

        // The value fits inside the arc: shrink rather than spill onto it.
        var size = Math.Min(34, r * 0.5f);
        while (size > 14 && ctx.Measure(reading.Value, size, Weight.Bold) > (r - Stroke) * 1.7f) size -= 2;
        ctx.Text(reading.Value, cx, cy - 4, size, Weight.Bold, align: SKTextAlign.Center);
        var y = cy + 20;
        if (reading.FromMiddle)
        {
            // Which side is which, under the arc's two ends.
            ctx.TextMiddle("Taken", rect.Left + t.Pad, y, 12, Weight.Regular, t.Soft);
            ctx.TextMiddle("Returned", rect.Right - t.Pad, y, 12, Weight.Regular, t.Soft, SKTextAlign.Right);
            y += 20;
        }
        // Two lines at most: a smaller size before dropping words.
        var captionSize = 14f;
        var lines = ctx.Wrap(reading.Caption, captionSize, Weight.Medium, rect.Width - 2 * t.Pad);
        while (lines.Count > 2 && captionSize > 11) lines = ctx.Wrap(reading.Caption, --captionSize, Weight.Medium, rect.Width - 2 * t.Pad);
        foreach (var line in lines.Take(2))
        {
            ctx.TextMiddle(line, cx, y, captionSize, Weight.Medium, t.Soft, SKTextAlign.Center, rect.Width - 2 * t.Pad);
            y += captionSize + 4;
        }
    }
}
