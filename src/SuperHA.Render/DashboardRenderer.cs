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
/// <param name="Page">Which page of the view, from 0; clamped to what exists.</param>
/// <param name="Status">Shown small in the header, e.g. "Offline" when the link to HA is down.</param>
/// <param name="Data">Calendar events etc. fetched beforehand, e.g. with <see cref="CalendarCache"/>.</param>
/// <param name="SettingsButton">A gear in the header that opens the app's settings (the tablet; the preview shows it too).</param>
public sealed record RenderOptions(int ViewIndex, DateTimeOffset Now, string? Status = null, bool ShowHeader = true, int Page = 0,
    RenderData? Data = null, bool SettingsButton = true);

/// <param name="Page">The page actually drawn (after clamping).</param>
public sealed record RenderResult(IReadOnlyList<HitRegion> Hits, int Page = 0, int PageCount = 1);

/// <summary>
/// Entry point: draws one view of a dashboard onto a canvas of the given pixel size. The tablet
/// calls this with its screen; the add-on calls <see cref="RenderPng"/> for the preview.
/// </summary>
public static class DashboardRenderer
{
    private const float HeaderHeight = 52, PagerHeight = 52;

    public static RenderResult Render(SKCanvas canvas, int widthPx, int heightPx, float scale,
        Dashboard dashboard, RenderOptions options, Func<string, EntityState?> states)
    {
        var ctx = Begin(canvas, scale, states, options.Now, options.Data);
        var area = new SKRect(0, 0, widthPx / scale, heightPx / scale);

        if (dashboard.Strategy is not null || dashboard.Views.Count == 0)
        {
            DrawMessage(ctx, area, "Nothing to show",
                dashboard.Strategy is not null
                    ? "This dashboard is generated automatically by HA. Take control of it (or pick another dashboard) to use it here."
                    : "This dashboard has no views yet.");
            return End(canvas, ctx);
        }

        var viewIndex = Math.Clamp(options.ViewIndex, 0, dashboard.Views.Count - 1);
        var view = dashboard.Views[viewIndex];
        var content = SKRect.Inflate(area, -ctx.Theme.Gap * 2, -ctx.Theme.Gap * 2);
        if (options.ShowHeader) content.Top = HeaderHeight + ctx.Theme.Gap * 2;

        if (view.Strategy is not null)
        {
            if (options.ShowHeader) DrawHeader(ctx, area, dashboard, viewIndex, options);
            DrawMessage(ctx, content, "Nothing to show", "This view is generated automatically by HA, so there are no cards to draw.");
            return End(canvas, ctx);
        }

        // Lay out for the full height first; if it takes more than one page, make room for the pager.
        var arrangement = ViewLayout.Arrange(ctx, view, content.Width, content.Height);
        if (arrangement.Pages > 1)
        {
            content.Bottom -= PagerHeight;
            arrangement = ViewLayout.Arrange(ctx, view, content.Width, content.Height);
        }

        var page = Math.Clamp(options.Page, 0, arrangement.Pages - 1);
        if (options.ShowHeader) DrawHeader(ctx, area, dashboard, viewIndex, options);
        ViewLayout.DrawPage(ctx, arrangement, content, page);
        if (arrangement.Pages > 1) DrawPager(ctx, area, page, arrangement.Pages);
        return End(canvas, ctx, page, arrangement.Pages);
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

    /// <summary>
    /// Approximates the Supernote panel: greys come out paler than on a monitor (a gamma of about
    /// 0.6 matches photos of a Nomad), then snap to its 16 levels. So a grey that vanishes on the
    /// tablet vanishes in the preview too.
    /// </summary>
    public static void SnapToEinkGreys(SKBitmap gray8)
    {
        Span<byte> map = stackalloc byte[256];
        for (var v = 0; v < 256; v++)
        {
            var lifted = 255 * Math.Pow(v / 255.0, 0.6);
            map[v] = (byte)((int)Math.Round(lifted / 17) * 17);
        }
        var pixels = gray8.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i++) pixels[i] = map[pixels[i]];
    }

    private static RenderContext Begin(SKCanvas canvas, float scale, Func<string, EntityState?> states, DateTimeOffset now,
        RenderData? data = null)
    {
        canvas.Clear(SKColors.White);
        canvas.Save();
        canvas.Scale(scale);
        return new RenderContext(canvas, scale, states, now) { Data = data ?? RenderData.Empty };
    }

    private static RenderResult End(SKCanvas canvas, RenderContext ctx, int page = 0, int pages = 1)
    {
        canvas.Restore();
        return new RenderResult(ctx.Hits, page, pages);
    }

    /// <summary>
    /// The header: the views as tabs (the current one filled black; tap another to go there), or just
    /// the title when there's one view; then any status, the settings gear and the clock on the right.
    /// Too many tabs to fit become "‹ Title ›", stepping through the views.
    /// </summary>
    private static void DrawHeader(RenderContext ctx, SKRect area, Dashboard dashboard, int viewIndex, RenderOptions options)
    {
        var t = ctx.Theme;
        var left = area.Left + t.Gap * 2;
        var right = area.Right - t.Gap * 2;
        var cy = HeaderHeight / 2 + 2;
        var clock = options.Now.ToString("HH:mm");
        ctx.TextMiddle(clock, right, cy, 24, Weight.Bold, align: SKTextAlign.Right);
        var x = right - ctx.Measure(clock, 24, Weight.Bold) - 12;
        if (options.SettingsButton)
        {
            ctx.Icon("mdi:cog-outline", x - 14, cy, 26);
            ctx.AddHit(new SKRect(x - 36, 0, x + 6, HeaderHeight), "", TapAction.Settings);
            x -= 28 + 14;
        }
        if (options.Status is { Length: > 0 } status)
        {
            ctx.TextMiddle(status, x, cy, 14, Weight.Medium, t.Soft, SKTextAlign.Right, (right - left) * 0.4f);
            x -= Math.Min(ctx.Measure(status, 14, Weight.Medium), (right - left) * 0.4f) + 16;
        }
        var room = Math.Max(40, x - left - 8);
        var views = dashboard.Views;

        if (views.Count <= 1)
            ctx.TextMiddle(TabTitle(dashboard, viewIndex) ?? "Home", left, cy, 24, Weight.Bold, maxWidth: room);
        else if (TabWidths(ctx, dashboard).Sum() <= room) DrawTabs(ctx, dashboard, viewIndex, left, cy);
        else DrawViewStepper(ctx, dashboard, viewIndex, left, cy, room);
        ctx.Line(left, HeaderHeight, right, HeaderHeight, t.Ink, 2);
    }

    private const float TabFont = 19, TabPad = 12, TabIcon = 24;

    /// <summary>A view's tab text: its title, or (with only an icon) null, or its path or number.</summary>
    private static string? TabTitle(Dashboard dashboard, int i)
    {
        var v = dashboard.Views[i];
        if (v.Title is { Length: > 0 } title) return title;
        if (v.Icon is not null && Icons.Mdi.Exists(v.Icon)) return null;
        if (dashboard.Views.Count == 1) return dashboard.Title;
        return v.Path is { Length: > 0 } path ? StateFormatter.Titleize(path) : $"View {i + 1}";
    }

    private static List<float> TabWidths(RenderContext ctx, Dashboard dashboard) =>
        dashboard.Views.Select((_, i) => (TabTitle(dashboard, i) is { } text ? ctx.Measure(text, TabFont, Weight.Bold) : TabIcon) + TabPad * 2 + 4).ToList();

    private static void DrawTab(RenderContext ctx, Dashboard dashboard, int i, SKRect pill, bool current)
    {
        var t = ctx.Theme;
        if (current) ctx.Fill(pill, t.Ink, pill.Height / 2);
        var fg = current ? t.Paper : t.Ink;
        if (TabTitle(dashboard, i) is { } text)
            ctx.TextMiddle(text, pill.MidX, pill.MidY, TabFont, current ? Weight.Bold : Weight.Medium, fg, SKTextAlign.Center, pill.Width - 8);
        else ctx.Icon(dashboard.Views[i].Icon, pill.MidX, pill.MidY, TabIcon, fg);
    }

    private static void DrawTabs(RenderContext ctx, Dashboard dashboard, int viewIndex, float left, float cy)
    {
        var x = left - TabPad; // the first tab's text lines up with the page margin
        var widths = TabWidths(ctx, dashboard);
        for (var i = 0; i < dashboard.Views.Count; i++)
        {
            var pill = new SKRect(x, cy - 18, x + widths[i] - 4, cy + 18);
            if (i == viewIndex && pill.Left < 0) pill.Offset(-pill.Left + 2, 0);
            DrawTab(ctx, dashboard, i, pill, i == viewIndex);
            if (i != viewIndex) ctx.AddHit(new SKRect(pill.Left, 0, pill.Right, HeaderHeight), "", TapAction.ShowView, target: i);
            x += widths[i];
        }
    }

    /// <summary>"‹ Energy ›" when the tabs don't fit: the arrows step to the previous and next view.</summary>
    private static void DrawViewStepper(RenderContext ctx, Dashboard dashboard, int viewIndex, float left, float cy, float room)
    {
        var t = ctx.Theme;
        var count = dashboard.Views.Count;
        const float Arrow = 36;
        var pill = new SKRect(left + Arrow, cy - 18, left + room - Arrow, cy + 18);
        DrawTab(ctx, dashboard, viewIndex, pill, current: true);
        foreach (var (cx, delta, isLeft) in new[] { (left + Arrow / 2, -1, true), (left + room - Arrow / 2, +1, false) })
        {
            var d = isLeft ? 1 : -1;
            ctx.Line(cx + 5 * d, cy - 9, cx - 5 * d, cy, t.Ink, 3);
            ctx.Line(cx - 5 * d, cy, cx + 5 * d, cy + 9, t.Ink, 3);
            ctx.AddHit(new SKRect(cx - Arrow / 2 - 6, 0, cx + Arrow / 2 + 6, HeaderHeight), "", TapAction.ShowView,
                target: (viewIndex + delta + count) % count);
        }
    }

    /// <summary>
    /// "‹  2 / 3  ›" at the bottom: shows there's more, and its arrows are tap targets (swiping
    /// works too). E-ink can't scroll smoothly, so views are read a page at a time.
    /// </summary>
    private static void DrawPager(RenderContext ctx, SKRect area, int page, int pages)
    {
        var t = ctx.Theme;
        const float ArrowWidth = 64, Height = 40;
        var label = $"{page + 1} / {pages}";
        var labelWidth = Math.Max(64, ctx.Measure(label, 17, Weight.Bold) + 16);
        var width = labelWidth + ArrowWidth * 2;
        var cy = area.Bottom - t.Gap * 2 - Height / 2;
        var pill = new SKRect(area.MidX - width / 2, cy - Height / 2, area.MidX + width / 2, cy + Height / 2);
        ctx.Fill(pill, t.Ink, Height / 2);

        var prev = new SKRect(pill.Left, pill.Top, pill.Left + ArrowWidth, pill.Bottom);
        var next = new SKRect(pill.Right - ArrowWidth, pill.Top, pill.Right, pill.Bottom);
        DrawChevron(ctx, prev.MidX, cy, left: true, enabled: page > 0);
        DrawChevron(ctx, next.MidX, cy, left: false, enabled: page < pages - 1);
        ctx.TextMiddle(label, area.MidX, cy, 17, Weight.Bold, t.Paper, SKTextAlign.Center);

        // Generous targets: a finger on e-ink is imprecise.
        if (page > 0) ctx.AddHit(SKRect.Inflate(prev, 12, 12), "", TapAction.PagePrevious);
        if (page < pages - 1) ctx.AddHit(SKRect.Inflate(next, 12, 12), "", TapAction.PageNext);
    }

    private static void DrawChevron(RenderContext ctx, float cx, float cy, bool left, bool enabled)
    {
        var color = enabled ? ctx.Theme.Paper : new SKColor(0x6A, 0x6A, 0x6A);
        var d = left ? 1 : -1;
        ctx.Line(cx + 4 * d, cy - 8, cx - 4 * d, cy, color, 3);
        ctx.Line(cx - 4 * d, cy, cx + 4 * d, cy + 8, color, 3);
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
