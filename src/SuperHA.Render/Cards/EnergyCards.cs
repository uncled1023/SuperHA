using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>How each energy flow is filled, since e-ink can't tell them apart by colour.</summary>
internal enum EnergyFill { Grid, Solar, Battery, Returned, Stored }

internal static class EnergyDraw
{
    public static void Fill(RenderContext ctx, SKRect rect, EnergyFill fill)
    {
        if (rect.Width < 0.5f || rect.Height < 0.5f) return;
        var t = ctx.Theme;
        switch (fill)
        {
            case EnergyFill.Grid: ctx.Fill(rect, t.Ink); break;
            case EnergyFill.Solar: ctx.Fill(rect, t.Wash); break;
            case EnergyFill.Battery or EnergyFill.Stored:
                ctx.Fill(rect, t.Paper);
                ctx.Canvas.Save();
                ctx.Canvas.ClipRect(rect);
                for (var x = rect.Left - rect.Height; x < rect.Right; x += 6)
                    ctx.Line(x, rect.Bottom, x + rect.Height, rect.Top, t.Ink, 1.5f);
                ctx.Canvas.Restore();
                if (fill == EnergyFill.Stored) ctx.Stroke(rect, t.Ink, 1.5f);
                break;
            case EnergyFill.Returned:
                ctx.Fill(rect, t.Paper);
                ctx.Stroke(rect, t.Ink, 1.5f);
                break;
        }
    }

    public static void Swatch(RenderContext ctx, float x, float cy, EnergyFill fill) =>
        Fill(ctx, new SKRect(x, cy - 7, x + 14, cy + 7), fill);

    public static string Kwh(double kwh) => kwh >= 100 ? $"{kwh:0} kWh" : kwh >= 10 ? $"{kwh:0.#} kWh" : $"{kwh:0.##} kWh";

    /// <summary>Common states: still loading, or no energy set up. Returns true when there's a day to draw.</summary>
    public static bool Ready(RenderContext ctx, SKRect area, out EnergyDay day)
    {
        day = null!;
        var energy = ctx.Data.Energy;
        var message = energy is null ? "Loading energy…" : energy.Day is null ? "No energy sources set up in HA's energy dashboard" : null;
        if (message is not null)
        {
            ctx.TextMiddle(message, area.MidX, area.MidY, 15, Weight.Regular, ctx.Theme.Soft, SKTextAlign.Center, area.Width - 16);
            return false;
        }
        day = energy!.Day!;
        return true;
    }

    public static string DeviceName(RenderContext ctx, EnergyDevice device) =>
        device.Name ?? ctx.State(device.Statistic)?.FriendlyName ?? device.Statistic;
}

/// <summary><c>type: energy-date-selection</c>: which day the energy cards show (today), and today's total so far.</summary>
public sealed class EnergyDateCard(JsonElement config) : Card(config)
{
    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    public override float Measure(RenderContext ctx, float width) => 56;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        ctx.Icon("mdi:calendar-today", left + 12, rect.MidY, 24);
        ctx.TextMiddle("Today", left + 34, rect.MidY, 18, Weight.Bold);
        var date = ctx.Now.LocalDateTime.ToString("ddd d MMM", CultureInfo.CurrentCulture);
        ctx.TextMiddle(date, left + 34 + ctx.Measure("Today", 18, Weight.Bold) + 10, rect.MidY, 15, Weight.Regular, t.Soft);
        if (ctx.Data.Energy?.Day is { } day)
            ctx.TextMiddle($"{EnergyDraw.Kwh(day.Consumption)} used", rect.Right - t.Pad, rect.MidY, 15, Weight.Bold, align: SKTextAlign.Right);
    }
}

/// <summary>
/// <c>type: energy-usage-graph</c>: today hour by hour. Above the line, where the home's energy came
/// from (grid solid, solar grey, battery hatched); below it, what went back (to the grid outlined,
/// into the battery hatched and outlined). Totals in the legend.
/// </summary>
public sealed class EnergyUsageCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, LegendRow = 24, ChartHeight = 190, AxisHeight = 22;

    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    private static List<(EnergyFill Fill, string Text)> Legend(EnergyDay day)
    {
        var legend = new List<(EnergyFill Fill, string Text)> { (EnergyFill.Grid, $"Grid {EnergyDraw.Kwh(day.FromGrid)}") };
        if (day.HasSolar) legend.Add((EnergyFill.Solar, $"Solar {EnergyDraw.Kwh(day.SolarUsed)}"));
        if (day.HasBattery) legend.Add((EnergyFill.Battery, $"Battery {EnergyDraw.Kwh(day.BatteryOut)}"));
        if (day.HasReturn) legend.Add((EnergyFill.Returned, $"Returned {EnergyDraw.Kwh(day.ToGrid)}"));
        if (day.HasBattery) legend.Add((EnergyFill.Stored, $"Stored {EnergyDraw.Kwh(day.BatteryIn)}"));
        return legend;
    }

    /// <summary>Legend entries flow onto as many lines as the width needs.</summary>
    private static int LegendLines(RenderContext ctx, List<(EnergyFill Fill, string Text)> legend, float width)
    {
        var lines = 1;
        var x = 0f;
        foreach (var (_, text) in legend)
        {
            var w = 20 + ctx.Measure(text, 13, Weight.Medium) + 16;
            if (x > 0 && x + w > width) { lines++; x = 0; }
            x += w;
        }
        return lines;
    }

    public override float Measure(RenderContext ctx, float width)
    {
        var lines = ctx.Data.Energy?.Day is { } day ? LegendLines(ctx, Legend(day), width - 2 * ctx.Theme.Pad) : 1;
        return ctx.Theme.Pad * 2 + (Config.Str("title") is null ? 0 : TitleHeight) + lines * LegendRow + 6 + ChartHeight + AxisHeight;
    }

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
        var body = new SKRect(left, y, right, rect.Bottom - t.Pad);
        if (!EnergyDraw.Ready(ctx, body, out var day)) return;

        // Legend with today's totals, wrapping as needed.
        var lx = left;
        var ly = y + 12;
        foreach (var (fill, text) in Legend(day))
        {
            var w = 20 + ctx.Measure(text, 13, Weight.Medium) + 16;
            if (lx > left && lx + w > right) { lx = left; ly += LegendRow; }
            EnergyDraw.Swatch(ctx, lx, ly, fill);
            ctx.TextMiddle(text, lx + 20, ly, 13, Weight.Medium);
            lx += w;
        }
        y = ly + LegendRow - 6;

        // Scale: above the line for use, below for what went back.
        var up = day.Hours.Select(h => h.FromGrid + h.SolarUsed + h.BatteryOut).DefaultIfEmpty(0).Max();
        var down = day.Hours.Select(h => h.ToGrid + h.BatteryIn).DefaultIfEmpty(0).Max();
        var max = Math.Max(Math.Max(up, down), 0.1);
        var downShare = down > 0 ? (float)Math.Clamp(down / (up + down), 0.2, 0.45) : 0;
        var label = EnergyDraw.Kwh(up);
        var gutter = ctx.Measure(label, 12, Weight.Medium) + 8;
        var plot = new SKRect(left + gutter, y, right, y + ChartHeight);
        var axisY = plot.Bottom - plot.Height * downShare;
        var upScale = (axisY - plot.Top) / (float)Math.Max(up, 0.1);
        var downScale = down > 0 ? (plot.Bottom - axisY) / (float)down : 0;
        ctx.TextMiddle(label, left, plot.Top + 6, 12, Weight.Medium, t.Soft);
        ctx.TextMiddle("0", left, axisY, 12, Weight.Medium, t.Soft);

        var slot = plot.Width / 24;
        var bar = Math.Max(2, slot - 3);
        for (var h = 0; h < 24; h++)
        {
            var hour = day.Hours[h];
            var x = plot.Left + h * slot + (slot - bar) / 2;
            var top = axisY;
            foreach (var (value, fill) in new[] { (hour.FromGrid, EnergyFill.Grid), (hour.SolarUsed, EnergyFill.Solar), (hour.BatteryOut, EnergyFill.Battery) })
            {
                var height = (float)value * upScale;
                EnergyDraw.Fill(ctx, new SKRect(x, top - height, x + bar, top), fill);
                top -= height;
            }
            var bottom = axisY;
            foreach (var (value, fill) in new[] { (hour.ToGrid, EnergyFill.Returned), (hour.BatteryIn, EnergyFill.Stored) })
            {
                var height = (float)value * downScale;
                EnergyDraw.Fill(ctx, new SKRect(x, bottom, x + bar, bottom + height), fill);
                bottom += height;
            }
        }
        ctx.Line(plot.Left, axisY, plot.Right, axisY, t.Ink, 1.5f);
        foreach (var h in (int[])[0, 6, 12, 18])
            ctx.TextMiddle(h.ToString("00", CultureInfo.InvariantCulture), plot.Left + h * slot + slot / 2, plot.Bottom + 12, 12, Weight.Regular,
                t.Soft, SKTextAlign.Center);
        ctx.TextMiddle("24", plot.Right, plot.Bottom + 12, 12, Weight.Regular, t.Soft, SKTextAlign.Right);
    }
}

/// <summary>
/// <c>type: energy-sankey</c>, left to right: where today's energy came from (grid, solar, battery),
/// the home, and where it went (the biggest tracked devices, the rest as "Other", and "Untracked").
/// Band widths follow the energy; rows keep a readable minimum height.
/// </summary>
public sealed class EnergySankeyCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, Row = 28, RowGap = 4, Node = 10, MaxDeviceRows = 10, FooterHeight = 28, HomeHeight = 220;

    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    private static List<(string Name, double Kwh, EnergyFill Fill)> Sources(EnergyDay day)
    {
        var list = new List<(string, double, EnergyFill)> { ("Grid", day.FromGrid, EnergyFill.Grid) };
        if (day.HasSolar) list.Add(("Solar", day.SolarUsed, EnergyFill.Solar));
        if (day.HasBattery) list.Add(("Battery", day.BatteryOut, EnergyFill.Battery));
        return list.Where(s => s.Item2 > 0.001).ToList();
    }

    private static List<(string Name, double Kwh)> Destinations(RenderContext ctx, EnergyDay day)
    {
        var devices = day.TopLevelDevices.Where(d => d.Kwh > 0.001).ToList();
        var shown = devices.Take((int)MaxDeviceRows - 2).Select(d => (EnergyDraw.DeviceName(ctx, d.Device), d.Kwh)).ToList();
        var other = devices.Skip(shown.Count).Sum(d => d.Kwh);
        if (other > 0.001) shown.Add(($"{devices.Count - shown.Count} more devices", other));
        if (day.Untracked > 0.001) shown.Add(("Untracked", day.Untracked));
        return shown;
    }

    /// <summary>
    /// Rows for one side: each as tall as its band (energy share of the home node) but at least
    /// one text line, so small devices stay readable and big ones never overflow.
    /// </summary>
    private static List<(float Top, float Height, float Band)> Rows(IEnumerable<double> kwh, float top)
    {
        var values = kwh.ToList();
        var total = Math.Max(values.Sum(), 0.001);
        var rows = new List<(float, float, float)>();
        var y = top;
        foreach (var v in values)
        {
            var band = (float)(v / total) * HomeHeight;
            var height = Math.Max(band, Row);
            rows.Add((y, height, band));
            y += height + RowGap;
        }
        return rows;
    }

    private static float Extent(List<(float Top, float Height, float Band)> rows) =>
        rows.Count == 0 ? 0 : rows[^1].Top + rows[^1].Height - rows[0].Top;

    private float BodyHeight(RenderContext ctx, EnergyDay day) =>
        Math.Max(HomeHeight, Math.Max(Extent(Rows(Sources(day).Select(s => s.Kwh), 0)), Extent(Rows(Destinations(ctx, day).Select(d => d.Kwh), 0))));

    public override float Measure(RenderContext ctx, float width)
    {
        var body = ctx.Data.Energy?.Day is { Consumption: > 0.001 } day ? BodyHeight(ctx, day) : 80;
        return ctx.Theme.Pad * 2 + (Config.Str("title") is null ? 0 : TitleHeight) + body + FooterHeight;
    }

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
        var area = new SKRect(left, y, right, rect.Bottom - t.Pad - FooterHeight);
        if (!EnergyDraw.Ready(ctx, area, out var day)) return;
        var total = day.Consumption;
        if (total <= 0.001)
        {
            ctx.TextMiddle("No energy used yet today", area.MidX, area.MidY, 15, Weight.Regular, t.Soft, SKTextAlign.Center);
            return;
        }

        var sources = Sources(day);
        var destinations = Destinations(ctx, day);
        var body = BodyHeight(ctx, day);
        var homeX = area.Left + area.Width * 0.38f;
        var destX = area.Right - Node;
        var homeTop = area.Top + (body - HomeHeight) / 2;

        // Each column is centred in the body.
        var sourceRows = Rows(sources.Select(s => s.Kwh), 0);
        var destRows = Rows(destinations.Select(d => d.Kwh), 0);
        var sourceTop = area.Top + (body - Extent(sourceRows)) / 2;
        var destTop = area.Top + (body - Extent(destRows)) / 2;

        // 1. Bands, all first, so no band covers a label.
        var inY = homeTop;
        for (var i = 0; i < sources.Count; i++)
        {
            var (top, height, band) = sourceRows[i];
            Band(ctx, area.Left + Node, sourceTop + top + (height - band) / 2, band, homeX, inY, band);
            inY += band;
        }
        var outY = homeTop;
        for (var i = 0; i < destinations.Count; i++)
        {
            var (top, height, band) = destRows[i];
            Band(ctx, homeX + Node, outY, band, destX, destTop + top + (height - band) / 2, band);
            outY += band;
        }

        // 2. Nodes.
        ctx.Fill(new SKRect(homeX, homeTop, homeX + Node, homeTop + HomeHeight), t.Ink);
        for (var i = 0; i < sources.Count; i++)
        {
            var (top, height, band) = sourceRows[i];
            var node = new SKRect(area.Left, sourceTop + top + (height - band) / 2, area.Left + Node, sourceTop + top + (height + band) / 2);
            EnergyDraw.Fill(ctx, node, sources[i].Fill);
            ctx.Stroke(node, t.Ink, 1);
        }
        for (var i = 0; i < destinations.Count; i++)
        {
            var (top, height, band) = destRows[i];
            var node = new SKRect(destX, destTop + top + (height - Math.Max(band, 1)) / 2, destX + Node, destTop + top + (height + Math.Max(band, 1)) / 2);
            ctx.Fill(node, destinations[i].Name == "Untracked" ? t.Rule : t.Ink);
        }

        // 3. Labels on top.
        for (var i = 0; i < sources.Count; i++)
        {
            var (top, height, _) = sourceRows[i];
            Label(ctx, $"{sources[i].Name}  {EnergyDraw.Kwh(sources[i].Kwh)}", area.Left + Node + 4, sourceTop + top + height / 2,
                SKTextAlign.Left, homeX - area.Left - Node - 8);
        }
        for (var i = 0; i < destinations.Count; i++)
        {
            var (top, height, _) = destRows[i];
            Label(ctx, $"{destinations[i].Name}  {EnergyDraw.Kwh(destinations[i].Kwh)}", destX - 6, destTop + top + height / 2,
                SKTextAlign.Right, destX - homeX - Node - 24);
        }

        ctx.TextMiddle($"Home used {EnergyDraw.Kwh(total)} today", rect.MidX, rect.Bottom - t.Pad - FooterHeight / 2 + 2, 14, Weight.Bold,
            align: SKTextAlign.Center, maxWidth: rect.Width - 2 * t.Pad);
    }

    /// <summary>A curved band from (x0, y0..y0+h0) to (x1, y1..y1+h1).</summary>
    private static void Band(RenderContext ctx, float x0, float y0, float h0, float x1, float y1, float h1)
    {
        if (h0 < 0.3f && h1 < 0.3f) return;
        var mid = (x0 + x1) / 2;
        using var builder = new SKPathBuilder();
        builder.MoveTo(x0, y0);
        builder.CubicTo(mid, y0, mid, y1, x1, y1);
        builder.LineTo(x1, y1 + h1);
        builder.CubicTo(mid, y1 + h1, mid, y0 + h0, x0, y0 + h0);
        builder.Close();
        using var path = builder.Detach();
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(0xCC, 0xCC, 0xCC) };
        ctx.Canvas.DrawPath(path, paint);
    }

    /// <summary>A label on a white pill so it stays readable over the bands.</summary>
    private static void Label(RenderContext ctx, string text, float x, float cy, SKTextAlign align, float maxWidth, bool bold = false)
    {
        var weight = bold ? Weight.Bold : Weight.Medium;
        var width = Math.Min(ctx.Measure(text, 13, weight), Math.Max(20, maxWidth)) + 10;
        var leftEdge = align switch { SKTextAlign.Right => x - width, SKTextAlign.Center => x - width / 2, _ => x };
        ctx.Fill(new SKRect(leftEdge, cy - 10, leftEdge + width, cy + 10), ctx.Theme.Paper, 6);
        ctx.TextMiddle(text, leftEdge + 5, cy, 13, weight, maxWidth: width - 10);
    }
}

/// <summary>
/// <c>type: energy-distribution</c>: grid, solar and battery around the home, each with today's kWh,
/// and arrows showing which way energy flowed.
/// </summary>
public sealed class EnergyDistributionCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44, Radius = 38;

    public override IEnumerable<DataNeed> Needs => [EnergyNeed.Today];

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 + (Config.Str("title") is null ? 0 : TitleHeight) + 300;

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
        var area = new SKRect(left, y, right, rect.Bottom - t.Pad);
        if (!EnergyDraw.Ready(ctx, area, out var day)) return;

        var cy = area.MidY;
        var grid = new SKPoint(area.Left + Radius + 4, cy);
        var home = new SKPoint(area.Right - Radius - 4, cy);
        var solar = new SKPoint(area.MidX, area.Top + Radius + 4);
        var battery = new SKPoint(area.MidX, area.Bottom - Radius - 4);

        Arrow(ctx, grid, home, day.FromGrid, below: false);
        if (day.HasReturn && day.ToGrid > 0.001) Arrow(ctx, home, grid, day.ToGrid, below: true);
        if (day.HasSolar) Arrow(ctx, solar, home, day.SolarUsed, below: false);
        if (day.HasBattery) Arrow(ctx, battery, home, day.BatteryOut, below: true);

        Node(ctx, grid, "mdi:transmission-tower", "Grid", day.FromGrid, filled: false);
        Node(ctx, home, "mdi:home", "Home", day.Consumption, filled: true);
        if (day.HasSolar) Node(ctx, solar, "mdi:solar-power", "Solar", day.Solar, filled: false);
        if (day.HasBattery) Node(ctx, battery, "mdi:battery", "Battery", day.BatteryOut, filled: false);
    }

    private static void Node(RenderContext ctx, SKPoint c, string icon, string name, double kwh, bool filled)
    {
        var t = ctx.Theme;
        ctx.Circle(c.X, c.Y, Radius, t.Paper, filled: true);
        if (filled) ctx.Circle(c.X, c.Y, Radius, t.Ink, filled: true);
        else ctx.Circle(c.X, c.Y, Radius, t.Ink, filled: false, strokeWidth: 3);
        var fg = filled ? t.Paper : t.Ink;
        ctx.Icon(icon, c.X, c.Y - 12, 24, fg);
        ctx.TextMiddle(EnergyDraw.Kwh(kwh), c.X, c.Y + 14, 13, Weight.Bold, fg, SKTextAlign.Center, Radius * 2 - 6);
        ctx.TextMiddle(name, c.X, c.Y + Radius + 14, 13, Weight.Medium, t.Soft, SKTextAlign.Center);
    }

    private static void Arrow(RenderContext ctx, SKPoint from, SKPoint to, double kwh, bool below)
    {
        if (kwh <= 0.001) return;
        var t = ctx.Theme;
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var ux = dx / length;
        var uy = dy / length;
        var offset = below ? 8 : -8; // two arrows between the same nodes sit side by side
        var nx = -uy * offset;
        var ny = ux * offset;
        var a = new SKPoint(from.X + ux * (Radius + 4) + nx, from.Y + uy * (Radius + 4) + ny);
        var b = new SKPoint(to.X - ux * (Radius + 10) + nx, to.Y - uy * (Radius + 10) + ny);
        ctx.Line(a.X, a.Y, b.X, b.Y, t.Ink, 2.5f);
        // Arrowhead.
        var head = 10f;
        ctx.Line(b.X, b.Y, b.X - ux * head - uy * head * 0.6f, b.Y - uy * head + ux * head * 0.6f, t.Ink, 2.5f);
        ctx.Line(b.X, b.Y, b.X - ux * head + uy * head * 0.6f, b.Y - uy * head - ux * head * 0.6f, t.Ink, 2.5f);
    }
}
