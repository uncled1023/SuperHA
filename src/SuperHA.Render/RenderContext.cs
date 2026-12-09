using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render;

public enum TapAction
{
    None,
    /// <summary>Toggle the entity (homeassistant.toggle).</summary>
    Toggle,
    /// <summary>Board navigation, handled by the host itself; EntityId is empty.</summary>
    PagePrevious,
    PageNext,
    /// <summary>Call <see cref="HitRegion.Call"/> (set brightness, temperature, mode...).</summary>
    Service,
    /// <summary>Show another view (tab) of the dashboard: <see cref="HitRegion.Target"/> is its index. Handled by the host.</summary>
    ShowView,
    /// <summary>Open the app's settings (the gear in the header). Handled by the host.</summary>
    Settings,
}

/// <summary>A service call a tap makes, e.g. <c>light.turn_on</c> with <c>{"brightness_pct": 60}</c>.</summary>
public sealed record ServiceCall(string Domain, string Service, string EntityId, System.Text.Json.Nodes.JsonObject? Data = null);

/// <summary>A tappable area, in device pixels, reported back to the tablet for touch handling.</summary>
/// <param name="Call">For <see cref="TapAction.Service"/>: what to call.</param>
/// <param name="Target">For <see cref="TapAction.ShowView"/>: the view's index.</param>
public sealed record HitRegion(SKRect Rect, string EntityId, TapAction Action, ServiceCall? Call = null, int Target = 0);

/// <summary>
/// Everything a card needs while drawing. The canvas is pre-scaled, so cards draw in layout units.
/// Not thread-safe: one context per render.
/// </summary>
public sealed class RenderContext
{
    private readonly Func<string, EntityState?> _states;
    private readonly SKPaint _paint = new() { IsAntialias = true };

    public RenderContext(SKCanvas canvas, float scale, Func<string, EntityState?> states, DateTimeOffset now, Theme? theme = null)
    {
        Canvas = canvas;
        Scale = scale;
        _states = states;
        Now = now;
        Theme = theme ?? Theme.Default;
    }

    public SKCanvas Canvas { get; }
    public float Scale { get; }
    public Theme Theme { get; }
    public DateTimeOffset Now { get; }
    public List<HitRegion> Hits { get; } = [];

    /// <summary>Set while drawing inside a stack-in-card: cards skip their own border.</summary>
    public bool Frameless { get; set; }

    /// <summary>Data fetched before the render (calendar events).</summary>
    public RenderData Data { get; init; } = RenderData.Empty;

    public EntityState? State(string? entityId) => entityId is null ? null : _states(entityId);

    /// <summary>A tap target that calls a service.</summary>
    public void AddServiceHit(SKRect unitsRect, ServiceCall call) => AddHit(unitsRect, call.EntityId, TapAction.Service, call);

    public void AddHit(SKRect unitsRect, string entityId, TapAction action, ServiceCall? call = null, int target = 0)
    {
        if (action == TapAction.None) return;
        // Units → device pixels, then cut to what's visible: cards clipped at the screen edge
        // must not leave tap targets off-screen.
        var rect = Canvas.TotalMatrix.MapRect(unitsRect);
        if (!rect.IntersectsWith(Canvas.DeviceClipBounds)) return;
        rect.Intersect(Canvas.DeviceClipBounds);
        Hits.Add(new HitRegion(rect, entityId, action, call, target));
    }

    // ---- Text ----

    public float Measure(string text, float size, Weight weight = Weight.Regular) =>
        Theme.Font(size, weight).MeasureText(text);

    /// <summary>Draws text with its baseline at <paramref name="y"/>.</summary>
    public void Text(string text, float x, float y, float size, Weight weight = Weight.Regular, SKColor? color = null,
        SKTextAlign align = SKTextAlign.Left, float maxWidth = float.MaxValue)
    {
        if (string.IsNullOrEmpty(text)) return;
        var font = Theme.Font(size, weight);
        if (maxWidth < float.MaxValue) text = Ellipsize(text, font, maxWidth);
        _paint.Style = SKPaintStyle.Fill;
        _paint.Color = color ?? Theme.Ink;
        Canvas.DrawText(text, x, y, align, font, _paint);
    }

    /// <summary>Draws text vertically centred on <paramref name="centerY"/>.</summary>
    public void TextMiddle(string text, float x, float centerY, float size, Weight weight = Weight.Regular, SKColor? color = null,
        SKTextAlign align = SKTextAlign.Left, float maxWidth = float.MaxValue)
    {
        var m = Theme.Font(size, weight).Metrics;
        Text(text, x, centerY - (m.Ascent + m.Descent) / 2, size, weight, color, align, maxWidth);
    }

    /// <summary>The largest size from <paramref name="size"/> down to <paramref name="min"/> at which the text fits the width.</summary>
    public float Fit(string text, float size, float min, Weight weight, float width)
    {
        while (size > min && Measure(text, size, weight) > width) size -= 1;
        return size;
    }

    public List<string> Wrap(string text, float size, Weight weight, float width)
    {
        var font = Theme.Font(size, weight);
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", "").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (font.MeasureText(candidate) <= width || line.Length == 0) line = candidate;
                else { lines.Add(line); line = word; }
            }
            lines.Add(line);
        }
        return lines;
    }

    private static string Ellipsize(string text, SKFont font, float maxWidth)
    {
        if (font.MeasureText(text) <= maxWidth) return text;
        const string dots = "…";
        var lo = 0;
        var hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (font.MeasureText(text[..mid].TrimEnd() + dots) <= maxWidth) lo = mid; else hi = mid - 1;
        }
        return lo == 0 ? dots : text[..lo].TrimEnd() + dots;
    }

    // ---- Shapes ----

    public void Fill(SKRect rect, SKColor color, float radius = 0)
    {
        _paint.Style = SKPaintStyle.Fill;
        _paint.Color = color;
        if (radius > 0) Canvas.DrawRoundRect(rect, radius, radius, _paint); else Canvas.DrawRect(rect, _paint);
    }

    public void Stroke(SKRect rect, SKColor color, float width, float radius = 0)
    {
        _paint.Style = SKPaintStyle.Stroke;
        _paint.StrokeWidth = width;
        _paint.Color = color;
        var r = SKRect.Inflate(rect, -width / 2, -width / 2);
        if (radius > 0) Canvas.DrawRoundRect(r, radius, radius, _paint); else Canvas.DrawRect(r, _paint);
    }

    public void Line(float x0, float y0, float x1, float y1, SKColor color, float width)
    {
        _paint.Style = SKPaintStyle.Stroke;
        _paint.StrokeWidth = width;
        _paint.StrokeCap = SKStrokeCap.Butt;
        _paint.Color = color;
        Canvas.DrawLine(x0, y0, x1, y1, _paint);
    }

    public void Circle(float cx, float cy, float r, SKColor color, bool filled, float strokeWidth = 2)
    {
        _paint.Style = filled ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
        _paint.StrokeWidth = strokeWidth;
        _paint.Color = color;
        Canvas.DrawCircle(cx, cy, filled ? r : r - strokeWidth / 2, _paint);
    }

    /// <summary>Arc with angles in degrees, 0° = 3 o'clock, clockwise.</summary>
    public void Arc(SKRect oval, float startDeg, float sweepDeg, SKColor color, float width, bool roundCaps = true)
    {
        if (Math.Abs(sweepDeg) < 0.01f) return;
        _paint.Style = SKPaintStyle.Stroke;
        _paint.StrokeWidth = width;
        _paint.StrokeCap = roundCaps ? SKStrokeCap.Round : SKStrokeCap.Butt;
        _paint.Color = color;
        Canvas.DrawArc(oval, startDeg, sweepDeg, useCenter: false, _paint);
        _paint.StrokeCap = SKStrokeCap.Butt;
    }

    /// <summary>Draws an <c>mdi:</c> icon centred on (cx, cy). False if there's no such icon (the caller draws a fallback).</summary>
    public bool Icon(string? icon, float cx, float cy, float size, SKColor? color = null) =>
        SuperHA.Render.Icons.Mdi.Draw(Canvas, icon, cx, cy, size, color ?? Theme.Ink);

    /// <summary>The standard card outline. HA's shadows mean nothing on e-ink; a thin rounded border does.</summary>
    public void CardFrame(SKRect rect)
    {
        if (Frameless)
        {
            Fill(rect, Theme.Paper);
            return;
        }
        Fill(rect, Theme.Paper, Theme.Radius);
        Stroke(rect, Theme.Ink, Theme.Border, Theme.Radius);
    }

    /// <summary>Small round status mark: filled when active. Stands in for HA's coloured icons.</summary>
    public void StateDot(float cx, float cy, float r, bool active, bool available = true)
    {
        if (!available)
        {
            Circle(cx, cy, r, Theme.Rule, filled: false, strokeWidth: 2);
            Line(cx - r * 0.6f, cy + r * 0.6f, cx + r * 0.6f, cy - r * 0.6f, Theme.Rule, 2);
            return;
        }
        Circle(cx, cy, r, Theme.Ink, filled: active, strokeWidth: 2.5f);
    }

    /// <summary>A toggle switch like HA's, in black and white.</summary>
    public void Toggle(float right, float centerY, bool on, bool available = true)
    {
        var track = new SKRect(right - 40, centerY - 11, right, centerY + 11);
        var color = available ? Theme.Ink : Theme.Rule;
        if (on) Fill(track, color, 11); else Stroke(track, color, 2, 11);
        var knobX = on ? track.Right - 11 : track.Left + 11;
        Circle(knobX, centerY, 7, on ? Theme.Paper : color, filled: true);
    }
}
