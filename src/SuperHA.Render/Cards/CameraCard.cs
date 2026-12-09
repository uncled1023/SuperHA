using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// Camera cards as still snapshots: <c>custom:webrtc-camera</c>, <c>picture-entity</c> and
/// <c>picture-glance</c> with a camera. E-ink can't play video, so the picture is a greyscale
/// still refreshed every few minutes, with the time it was taken in the corner. A
/// <c>picture-glance</c> keeps its row of entity icons along the bottom.
/// </summary>
public sealed class CameraCard(JsonElement config) : Card(config)
{
    private const float BandHeight = 40;

    /// <summary><c>camera_image</c> if set, else the card's entity when it's a camera.</summary>
    private string? Camera =>
        Config.Str("camera_image") is { Length: > 0 } image ? image
        : Config.Str("entity") is { } entity && entity.StartsWith("camera.", StringComparison.Ordinal) ? entity
        : null;

    private List<EntityRef> GlanceEntities => Type == "picture-glance"
        ? Config.Arr("entities").Select(EntityRef.Parse).Where(e => e.EntityId is not null).ToList()
        : [];

    public override IEnumerable<DataNeed> Needs => Camera is { } camera ? [new CameraNeed(camera)] : [];

    /// <summary><c>aspect_ratio</c> as "16:9", "16x9" or "56%"; otherwise the picture's own, or 16:9.</summary>
    private float Aspect(CameraStill? still)
    {
        var configured = Config.Str("aspect_ratio");
        if (configured is { Length: > 0 })
        {
            if (configured.EndsWith('%') && float.TryParse(configured[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                return pct / 100;
            var parts = configured.Split(':', 'x');
            if (parts.Length == 2 && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
                && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && w > 0)
                return h / w;
        }
        return still?.Image is { } image ? (float)image.Height / image.Width : 9f / 16;
    }

    private bool ShowBand => Type != "custom:webrtc-camera" && ((Config.Bool("show_name") ?? true) || (Config.Bool("show_state") ?? true) || GlanceEntities.Count > 0);

    public override float Measure(RenderContext ctx, float width) =>
        Math.Clamp(width * Aspect(Camera is null ? null : ctx.Data.Camera(Camera)), 80, 900);

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        var radius = ctx.Frameless ? 0 : t.Radius;
        ctx.Canvas.Save();
        ctx.Canvas.ClipRoundRect(new SKRoundRect(rect, radius), antialias: true);
        ctx.Fill(rect, t.Wash);

        var still = Camera is null ? null : ctx.Data.Camera(Camera);
        if (Camera is null)
            ctx.TextMiddle("No camera entity in this card", rect.MidX, rect.MidY, 15, Weight.Medium, align: SKTextAlign.Center);
        else if (still is null)
            ctx.TextMiddle("Loading snapshot…", rect.MidX, rect.MidY, 15, Weight.Medium, align: SKTextAlign.Center);
        else if (still.Image is not { } image)
        {
            var camera = ctx.State(Camera);
            var why = camera is null ? "Camera not found" : !camera.IsAvailable ? "Camera unavailable" : "The camera gave no picture";
            ctx.TextMiddle(why, rect.MidX, rect.MidY, 15, Weight.Medium, align: SKTextAlign.Center);
        }
        else
        {
            // Cover the card, cropping the picture's longer side.
            var scale = Math.Max(rect.Width / image.Width, rect.Height / image.Height);
            var w = image.Width * scale;
            var h = image.Height * scale;
            var dest = SKRect.Create(rect.MidX - w / 2, rect.MidY - h / 2, w, h);
            using var paint = new SKPaint { IsAntialias = true };
            ctx.Canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            TimeLabel(ctx, rect, still.Taken);
        }

        if (ShowBand) DrawBand(ctx, rect);
        ctx.Canvas.Restore();
        if (!ctx.Frameless) ctx.Stroke(rect, t.Ink, t.Border, t.Radius);
    }

    /// <summary>When the still was taken, so nobody mistakes it for live video.</summary>
    private static void TimeLabel(RenderContext ctx, SKRect rect, DateTimeOffset taken)
    {
        var text = taken.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);
        var w = ctx.Measure(text, 13, Weight.Bold) + 16;
        var pill = new SKRect(rect.Right - w - 8, rect.Top + 8, rect.Right - 8, rect.Top + 32);
        ctx.Fill(pill, ctx.Theme.Paper, 12);
        ctx.TextMiddle(text, pill.MidX, pill.MidY, 13, Weight.Bold, align: SKTextAlign.Center);
    }

    /// <summary>Black band at the bottom: name and state, or a picture-glance's entity icons.</summary>
    private void DrawBand(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        var band = new SKRect(rect.Left, rect.Bottom - BandHeight, rect.Right, rect.Bottom);
        ctx.Fill(band, t.Ink);
        var main = ctx.State(Config.Str("entity"));
        var left = band.Left + 12;
        var right = band.Right - 12;

        // picture-glance: icons from the right, each tappable.
        var x = right;
        foreach (var e in Enumerable.Reverse(GlanceEntities))
        {
            var state = ctx.State(e.EntityId);
            if (!ctx.Icon(EntityIcons.For(state, e.Config.Str("icon")), x - 14, band.MidY, 24, state?.IsAvailable == true ? t.Paper : t.Rule)) continue;
            if (state is not null) ctx.AddHit(SKRect.Create(x - 30, band.Top, 32, band.Height), state.EntityId, ResolveTap(e.Config, state));
            x -= 36;
        }

        var name = Config.Str("title") ?? Config.Str("name") ?? main?.FriendlyName ?? "";
        if (Config.Bool("show_state") != false && main is not null && Type == "picture-entity" && main.Domain != "camera")
        {
            var value = StateFormatter.Value(main);
            ctx.TextMiddle(value, x, band.MidY, 15, Weight.Bold, t.Paper, SKTextAlign.Right);
            x -= ctx.Measure(value, 15, Weight.Bold) + 12;
        }
        if (Config.Bool("show_name") != false)
            ctx.TextMiddle(name, left, band.MidY, 15, Weight.Medium, t.Paper, maxWidth: Math.Max(20, x - left - 8));
    }
}
