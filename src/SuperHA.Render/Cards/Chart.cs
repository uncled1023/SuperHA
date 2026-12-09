using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Cards;

/// <summary>
/// Graph drawing shared by the graph cards. Series are told apart by line style (solid, dashed,
/// dotted, dash-dot) instead of colour, and on/off history becomes a filled timeline bar.
/// </summary>
internal static class Chart
{
    public sealed record Series(string Label, IReadOnlyList<(DateTimeOffset Time, double Value)> Points, int Style);

    public static readonly int StyleCount = 4;

    /// <summary>Numeric points for an entity: its history in the window, plus the live state at "now".</summary>
    public static List<(DateTimeOffset, double)> Numeric(IReadOnlyList<HistoryPoint>? history, EntityState? current,
        DateTimeOffset start, DateTimeOffset now)
    {
        var points = new List<(DateTimeOffset, double)>();
        if (history is not null)
        {
            // The last value before the window starts is where the line enters it.
            var before = history.LastOrDefault(p => p.Time <= start && p.Value is not null);
            if (before?.Value is { } b) points.Add((start, b));
            foreach (var p in history)
                if (p.Time > start && p.Time <= now && p.Value is { } v) points.Add((p.Time, v));
        }
        if (current?.NumericState is { } live) points.Add((now, live));
        return points;
    }

    /// <summary>Draws series into <paramref name="plot"/>. With labels, min/max values go in a left gutter and times underneath.</summary>
    public static void DrawLines(RenderContext ctx, SKRect plot, IReadOnlyList<Series> series, DateTimeOffset start, DateTimeOffset end,
        bool labels, string? unit = null)
    {
        var t = ctx.Theme;
        var values = series.SelectMany(s => s.Points.Select(p => p.Value)).ToList();
        if (values.Count == 0)
        {
            ctx.TextMiddle("No history yet", plot.MidX, plot.MidY, 14, Weight.Regular, t.Soft, SKTextAlign.Center);
            return;
        }

        var min = values.Min();
        var max = values.Max();
        if (max - min < 1e-6) { min -= 1; max += 1; }
        var pad = (max - min) * 0.08;
        min -= pad;
        max += pad;

        if (labels)
        {
            var suffix = string.IsNullOrEmpty(unit) ? "" : " " + unit;
            var top = StateFormatter.Number(max - pad) + suffix;
            var bottom = StateFormatter.Number(min + pad) + suffix;
            var gutter = Math.Max(ctx.Measure(top, 12, Weight.Medium), ctx.Measure(bottom, 12, Weight.Medium)) + 8;
            ctx.TextMiddle(top, plot.Left, plot.Top + 6, 12, Weight.Medium, t.Soft);
            ctx.TextMiddle(bottom, plot.Left, plot.Bottom - 6, 12, Weight.Medium, t.Soft);
            var hours = (end - start).TotalHours;
            ctx.TextMiddle(hours >= 1 ? $"−{Math.Round(hours):0} h" : $"−{Math.Round(hours * 60):0} min", plot.Left + gutter, plot.Bottom + 12,
                12, Weight.Regular, t.Soft);
            ctx.TextMiddle("now", plot.Right, plot.Bottom + 12, 12, Weight.Regular, t.Soft, SKTextAlign.Right);
            plot = new SKRect(plot.Left + gutter, plot.Top, plot.Right, plot.Bottom);
        }

        ctx.Line(plot.Left, plot.Top, plot.Right, plot.Top, t.Rule, 1);
        ctx.Line(plot.Left, plot.Bottom, plot.Right, plot.Bottom, t.Rule, 1);

        var span = (end - start).TotalSeconds;
        float X(DateTimeOffset time) => plot.Left + (float)((time - start).TotalSeconds / span) * plot.Width;
        float Y(double v) => plot.Bottom - (float)((v - min) / (max - min)) * plot.Height;

        ctx.Canvas.Save();
        ctx.Canvas.ClipRect(SKRect.Inflate(plot, 2, 2));
        foreach (var s in series)
        {
            if (s.Points.Count == 0) continue;
            using var builder = new SKPathBuilder();
            builder.MoveTo(X(s.Points[0].Time), Y(s.Points[0].Value));
            foreach (var (time, value) in s.Points.Skip(1)) builder.LineTo(X(time), Y(value));
            using var path = builder.Detach();
            using var paint = LinePaint(t.Ink, s.Style, 2.5f);
            ctx.Canvas.DrawPath(path, paint);
        }
        ctx.Canvas.Restore();
    }

    /// <summary>A short sample of a series' line style, for legends.</summary>
    public static void DrawLegendSwatch(RenderContext ctx, float x, float cy, int style)
    {
        using var paint = LinePaint(ctx.Theme.Ink, style, 2.5f);
        ctx.Canvas.DrawLine(x, cy, x + 22, cy, paint);
    }

    /// <summary>On/off history as a bar: filled where the entity was active, light where unavailable.</summary>
    public static void DrawTimeline(RenderContext ctx, SKRect bar, string entityId, IReadOnlyList<HistoryPoint>? history,
        EntityState? current, DateTimeOffset start, DateTimeOffset end)
    {
        var t = ctx.Theme;
        var points = new List<HistoryPoint>();
        if (history is not null)
        {
            if (history.LastOrDefault(p => p.Time <= start) is { } before) points.Add(before with { Time = start });
            points.AddRange(history.Where(p => p.Time > start && p.Time <= end));
        }
        // The live state wins from when it changed (or the last recorded point, if history is newer).
        if (current is not null && (points.Count == 0 || points[^1].State != current.State))
        {
            var from = current.LastChanged > start ? current.LastChanged : start;
            if (points.Count > 0 && points[^1].Time > from) from = points[^1].Time;
            points.Add(new HistoryPoint(from, current.State));
        }

        var span = (end - start).TotalSeconds;
        float X(DateTimeOffset time) => bar.Left + (float)Math.Clamp((time - start).TotalSeconds / span, 0, 1) * bar.Width;
        for (var i = 0; i < points.Count; i++)
        {
            var from = X(points[i].Time);
            var to = i + 1 < points.Count ? X(points[i + 1].Time) : bar.Right;
            if (to - from < 0.5f) continue;
            var probe = new EntityState { EntityId = entityId, State = points[i].State };
            if (!probe.IsAvailable) ctx.Fill(new SKRect(from, bar.Top, to, bar.Bottom), t.Wash);
            else if (StateFormatter.IsActive(probe)) ctx.Fill(new SKRect(from, bar.Top, to, bar.Bottom), t.Ink);
        }
        ctx.Stroke(bar, t.Ink, 1.5f, 3);
    }

    private static SKPaint LinePaint(SKColor color, int style, float width)
    {
        var paint = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = color,
            StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        };
        paint.PathEffect = (style % StyleCount) switch
        {
            1 => SKPathEffect.CreateDash([9, 6], 0),
            2 => SKPathEffect.CreateDash([0.1f, 6], 0),
            3 => SKPathEffect.CreateDash([12, 5, 0.1f, 5], 0),
            _ => null,
        };
        return paint;
    }
}
