using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Layout;

namespace SuperHA.Render;

/// <summary>A screen to render for: the Supernote models, upright.</summary>
public sealed record DeviceProfile(string Id, string Name, int Width, int Height, float Scale)
{
    public static readonly DeviceProfile Nomad = new("nomad", "Supernote Nomad", 1404, 1872, 2);
    public static readonly DeviceProfile Manta = new("manta", "Supernote Manta", 1920, 2560, 2);
    public static readonly IReadOnlyList<DeviceProfile> All = [Nomad, Manta];

    public static DeviceProfile Find(string? id) => All.FirstOrDefault(d => d.Id == id) ?? Nomad;

    public DeviceProfile Landscape() => this with { Width = Math.Max(Width, Height), Height = Math.Min(Width, Height) };
}

/// <param name="ViewIndex">Which view (tab) of the dashboard; clamped to what exists.</param>
/// <param name="Status">Shown small in the header, e.g. "Offline" when the link to HA is down.</param>
public sealed record RenderOptions(int ViewIndex, DateTimeOffset Now, string? Status = null, bool ShowHeader = true);

public sealed record RenderResult(IReadOnlyList<HitRegion> Hits, bool Overflowed);

/// <summary>
/// Entry point: draws one view of a dashboard onto a canvas of the given pixel size. The tablet
/// calls this with its screen; the add-on calls <see cref="RenderPng"/> for the preview.
/// </summary>
public static class DashboardRenderer
{
    private const float HeaderHeight = 52;

    public static RenderResult Render(SKCanvas canvas, int widthPx, int heightPx, float scale,
        Dashboard dashboard, RenderOptions options, Func<string, EntityState?> states)
    {
        var ctx = Begin(canvas, scale, states, options.Now);
        var area = new SKRect(0, 0, widthPx / scale, heightPx / scale);

        if (dashboard.Strategy is not null || dashboard.Views.Count == 0)
        {
            DrawMessage(ctx, area, "Nothing to show",
                dashboard.Strategy is not null
                    ? "This dashboard is generated automatically by HA. Take control of it (or pick another dashboard) to use it here."
                    : "This dashboard has no views yet.");
            return End(canvas, ctx, false);
        }

        var view = dashboard.Views[Math.Clamp(options.ViewIndex, 0, dashboard.Views.Count - 1)];
        var content = SKRect.Inflate(area, -ctx.Theme.Gap * 2, -ctx.Theme.Gap * 2);
        if (options.ShowHeader)
        {
            DrawHeader(ctx, area, view.Title ?? dashboard.Title ?? "Home", options);
            content.Top = HeaderHeight + ctx.Theme.Gap;
        }

        if (view.Strategy is not null)
        {
            DrawMessage(ctx, content, "Nothing to show", "This view is generated automatically by HA, so there are no cards to draw.");
            return End(canvas, ctx, false);
        }

        var overflowed = ViewLayout.Draw(ctx, view, content);
        if (overflowed) DrawOverflowMark(ctx, area);
        return End(canvas, ctx, overflowed);
    }

    /// <summary>Full-screen message, e.g. "Not set up yet" or a connection error.</summary>
    public static void RenderMessage(SKCanvas canvas, int widthPx, int heightPx, float scale, string title, string message)
    {
        var ctx = Begin(canvas, scale, _ => null, DateTimeOffset.Now);
        DrawMessage(ctx, new SKRect(0, 0, widthPx / scale, heightPx / scale), title, message);
        canvas.Restore();
    }

    /// <summary>Renders to PNG. With <paramref name="einkGreys"/>, greys are snapped to the panel's 16 levels.</summary>
    public static (byte[] Png, RenderResult Result) RenderPng(DeviceProfile device, Dashboard dashboard, RenderOptions options,
        Func<string, EntityState?> states, bool einkGreys = true)
    {
        using var bitmap = new SKBitmap(device.Width, device.Height, SKColorType.Gray8, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        var result = Render(canvas, device.Width, device.Height, device.Scale, dashboard, options, states);
        if (einkGreys) SnapToEinkGreys(bitmap);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return (data.ToArray(), result);
    }

    public static byte[] RenderMessagePng(DeviceProfile device, string title, string message)
    {
        using var bitmap = new SKBitmap(device.Width, device.Height, SKColorType.Gray8, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        RenderMessage(canvas, device.Width, device.Height, device.Scale, title, message);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>The Supernote shows 16 greys; anti-aliasing and soft greys get quantised the same way here.</summary>
    public static void SnapToEinkGreys(SKBitmap gray8)
    {
        var pixels = gray8.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)((pixels[i] + 8) / 17 * 17);
    }

    private static RenderContext Begin(SKCanvas canvas, float scale, Func<string, EntityState?> states, DateTimeOffset now)
    {
        canvas.Clear(SKColors.White);
        canvas.Save();
        canvas.Scale(scale);
        return new RenderContext(canvas, scale, states, now);
    }

    private static RenderResult End(SKCanvas canvas, RenderContext ctx, bool overflowed)
    {
        canvas.Restore();
        return new RenderResult(ctx.Hits, overflowed);
    }

    private static void DrawHeader(RenderContext ctx, SKRect area, string title, RenderOptions options)
    {
        var t = ctx.Theme;
        var left = area.Left + t.Gap * 2;
        var right = area.Right - t.Gap * 2;
        var cy = HeaderHeight / 2 + 2;
        var clock = options.Now.ToString("HH:mm");
        ctx.TextMiddle(clock, right, cy, 24, Weight.Bold, align: SKTextAlign.Right);
        var clockWidth = ctx.Measure(clock, 24, Weight.Bold);
        if (options.Status is { Length: > 0 } status)
            ctx.TextMiddle(status, right - clockWidth - 16, cy, 14, Weight.Medium, t.Soft, SKTextAlign.Right, (right - left) * 0.4f);
        ctx.TextMiddle(title, left, cy, 24, Weight.Bold, maxWidth: (right - left) * 0.55f);
        ctx.Line(left, HeaderHeight, right, HeaderHeight, t.Ink, 2);
    }

    private static void DrawOverflowMark(RenderContext ctx, SKRect area)
    {
        const string text = "More below — this view is taller than the screen";
        var w = ctx.Measure(text, 13, Weight.Medium) + 24;
        var r = new SKRect(area.MidX - w / 2, area.Bottom - 30, area.MidX + w / 2, area.Bottom - 6);
        ctx.Fill(r, ctx.Theme.Ink, 12);
        ctx.TextMiddle(text, area.MidX, r.MidY, 13, Weight.Medium, ctx.Theme.Paper, SKTextAlign.Center);
    }

    private static void DrawMessage(RenderContext ctx, SKRect area, string title, string message)
    {
        var width = Math.Min(area.Width - 64, 480);
        var lines = ctx.Wrap(message, 18, Weight.Regular, width);
        var y = area.MidY - (lines.Count * 28 + 40) / 2;
        ctx.TextMiddle(title, area.MidX, y, 26, Weight.Bold, align: SKTextAlign.Center);
        y += 44;
        foreach (var line in lines)
        {
            ctx.TextMiddle(line, area.MidX, y, 18, Weight.Regular, ctx.Theme.Soft, SKTextAlign.Center);
            y += 28;
        }
    }
}
