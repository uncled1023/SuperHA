using System.Text.Json;
using System.Text.RegularExpressions;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: tile</c>: HA's default card in sections views. A round status mark stands in for the
/// coloured icon, and an active entity gets a solid black tile.
/// </summary>
public sealed class TileCard(JsonElement config) : Card(config)
{
    public override int DefaultGridColumns => 6;

    public override float Measure(RenderContext ctx, float width) => Config.Bool("vertical") == true ? 112 : 64;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        var active = state is not null && StateFormatter.IsActive(state);
        var fg = active ? t.Paper : t.Ink;
        var soft = active ? t.Paper : t.Soft;

        if (active) ctx.Fill(rect, t.Ink, t.Radius); else ctx.CardFrame(rect);

        var name = nameOverride ?? state?.FriendlyName ?? entityId ?? "";
        var value = state is null ? "not found" : StateFormatter.Value(state);

        if (Config.Bool("vertical") == true)
        {
            var cx = rect.MidX;
            DrawMark(ctx, cx, rect.Top + 30, active, state);
            ctx.TextMiddle(name, cx, rect.Top + 66, 16, Weight.Medium, fg, SKTextAlign.Center, rect.Width - 16);
            ctx.TextMiddle(value, cx, rect.Top + 88, 14, Weight.Regular, soft, SKTextAlign.Center, rect.Width - 16);
        }
        else
        {
            var cy = rect.MidY;
            DrawMark(ctx, rect.Left + 30, cy, active, state);
            var textLeft = rect.Left + 54;
            var maxWidth = rect.Right - textLeft - 10;
            ctx.TextMiddle(name, textLeft, cy - 10, 16, Weight.Medium, fg, maxWidth: maxWidth);
            ctx.TextMiddle(value, textLeft, cy + 11, 14, Weight.Regular, soft, maxWidth: maxWidth);
        }

        if (state is not null) ctx.AddHit(rect, state.EntityId, ResolveTap(Config, state));
    }

    private static void DrawMark(RenderContext ctx, float cx, float cy, bool active, EntityState? state)
    {
        if (active)
        {
            ctx.Circle(cx, cy, 18, ctx.Theme.Paper, filled: true);
            ctx.Circle(cx, cy, 7, ctx.Theme.Ink, filled: true);
        }
        else
        {
            ctx.Circle(cx, cy, 18, ctx.Theme.Wash, filled: true);
            ctx.StateDot(cx, cy, 7, false, state?.IsAvailable ?? false);
        }
    }
}

/// <summary><c>type: button</c>: a big tappable square with a name, inverted when on.</summary>
public sealed class ButtonCard(JsonElement config) : Card(config)
{
    public override int DefaultGridColumns => 3;

    public override float Measure(RenderContext ctx, float width) => Math.Clamp(width * 0.75f, 96, 150);

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        var active = state is not null && StateFormatter.IsActive(state);
        if (active) ctx.Fill(rect, t.Ink, t.Radius); else ctx.CardFrame(rect);
        var fg = active ? t.Paper : t.Ink;

        var showName = Config.Bool("show_name") ?? true;
        var showState = Config.Bool("show_state") ?? false;
        var textBlock = (showName ? 24 : 0) + (showState ? 20 : 0);
        var markY = rect.MidY - textBlock / 2f;
        var r = Math.Min(22, (rect.Height - textBlock) / 4);
        ctx.Circle(rect.MidX, markY, r, fg, filled: false, strokeWidth: 3);
        if (active) ctx.Circle(rect.MidX, markY, r * 0.45f, fg, filled: true);

        var y = markY + r + 18;
        if (showName)
        {
            ctx.TextMiddle(nameOverride ?? state?.FriendlyName ?? entityId ?? "", rect.MidX, y, 16, Weight.Medium, fg, SKTextAlign.Center, rect.Width - 12);
            y += 22;
        }
        if (showState && state is not null)
            ctx.TextMiddle(StateFormatter.Value(state), rect.MidX, y, 14, Weight.Regular, fg, SKTextAlign.Center, rect.Width - 12);

        if (state is not null) ctx.AddHit(rect, state.EntityId, ResolveTap(Config, state));
    }
}

/// <summary><c>type: entity</c> and <c>type: sensor</c>: one big value. (The sensor graph comes later.)</summary>
public sealed class EntityCard(JsonElement config) : Card(config)
{
    public override int DefaultGridColumns => 6;

    public override float Measure(RenderContext ctx, float width) => 116;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);

        var left = rect.Left + t.Pad;
        var width = rect.Width - 2 * t.Pad;
        ctx.TextMiddle(nameOverride ?? state?.FriendlyName ?? entityId ?? "", left, rect.Top + 28, 16, Weight.Medium, t.Soft, maxWidth: width);

        if (state is null)
        {
            ctx.TextMiddle("not found", left, rect.Top + 74, 20, Weight.Regular, t.Rule);
            return;
        }

        string value;
        string? unit = Config.Str("unit") ?? state.Unit;
        if (Config.Str("attribute") is { } attr && state.GetNumber(attr) is { } n) value = StateFormatter.Number(n);
        else if (state.NumericState is { } num) value = StateFormatter.Number(num);
        else { value = StateFormatter.Value(state); unit = null; }

        var baseline = rect.Top + 90;
        ctx.Text(value, left, baseline, 46, Weight.Bold, maxWidth: width);
        if (unit is not null)
            ctx.Text(unit, left + ctx.Measure(value, 46, Weight.Bold) + 6, baseline, 22, Weight.Medium, t.Soft);
        ctx.AddHit(rect, state.EntityId, ResolveTap(Config, state));
    }
}

/// <summary><c>type: heading</c>: section titles in sections views.</summary>
public sealed class HeadingCard(JsonElement config) : Card(config)
{
    private bool Subtitle => Config.Str("heading_style") == "subtitle";

    public override float Measure(RenderContext ctx, float width) => Subtitle ? 36 : 48;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var text = Config.Str("heading") ?? "";
        if (Subtitle) ctx.TextMiddle(text, rect.Left + 4, rect.MidY + 2, 16, Weight.Medium, ctx.Theme.Soft, maxWidth: rect.Width - 8);
        else ctx.TextMiddle(text, rect.Left + 4, rect.MidY + 4, 22, Weight.Bold, maxWidth: rect.Width - 8);
    }
}

/// <summary>
/// <c>type: markdown</c>: plain text with the markdown symbols stripped. Jinja templates can't be
/// evaluated here; they're shown dimmed so it's obvious.
/// </summary>
public sealed class MarkdownCard(JsonElement config) : Card(config)
{
    private const float Size = 16, LineHeight = 24, TitleHeight = 44;

    private string? Title => Config.Str("title");

    private string Content => string.Join('\n', (Config.Str("content") ?? "").Split('\n').Select(Clean));

    private static string Clean(string line)
    {
        var s = line.Trim().TrimStart('#', '>').Trim().Replace("**", "").Replace("__", "").Replace("`", "");
        s = Regex.Replace(s, "<[^>]+>", "");
        s = Regex.Replace(s, @"(?<!\w)[*_]([^*_]+)[*_](?!\w)", "$1"); // *emphasis*
        return s.StartsWith("- ") || s.StartsWith("* ") ? "•  " + s[2..] : s;
    }

    private bool HasTemplates => (Config.Str("content") ?? "").Contains("{{") || (Config.Str("content") ?? "").Contains("{%");

    public override float Measure(RenderContext ctx, float width)
    {
        var lines = ctx.Wrap(Content, Size, Weight.Regular, width - 2 * ctx.Theme.Pad);
        return ctx.Theme.Pad * 2 + (Title is null ? 0 : TitleHeight) + lines.Count * LineHeight;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var y = rect.Top + t.Pad;
        if (Title is { } title)
        {
            ctx.TextMiddle(title, left, y + 14, 22, Weight.Bold, maxWidth: rect.Width - 2 * t.Pad);
            y += TitleHeight;
        }
        var color = HasTemplates ? t.Soft : t.Ink;
        foreach (var line in ctx.Wrap(Content, Size, Weight.Regular, rect.Width - 2 * t.Pad))
        {
            ctx.TextMiddle(line, left, y + LineHeight / 2, Size, Weight.Regular, color);
            y += LineHeight;
        }
    }
}
