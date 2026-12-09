using System.Text.Json;
using System.Text.RegularExpressions;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: tile</c>: HA's default card in sections views. A round status mark stands in for the
/// coloured icon, and an active entity gets a solid black tile.
/// </summary>
public sealed class TileCard(JsonElement config) : Card(config)
{
    public override int DefaultGridColumns => 6;

    private float HeadHeight => Config.Bool("vertical") == true ? 112 : 64;

    public override float Measure(RenderContext ctx, float width) =>
        HeadHeight + Features.Height(Features.Supported(Config, ctx.State(Config.Str("entity"))).Count);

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
        var value = state is null ? "not found" : Features.StateContent(Config, state, ctx.Now);
        var head = new SKRect(rect.Left, rect.Top, rect.Right, rect.Top + HeadHeight);

        if (Config.Bool("vertical") == true)
        {
            var cx = head.MidX;
            DrawMark(ctx, cx, head.Top + 30, active, state, Config.Str("icon"));
            ctx.TextMiddle(name, cx, head.Top + 66, 16, Weight.Medium, fg, SKTextAlign.Center, head.Width - 16);
            ctx.TextMiddle(value, cx, head.Top + 88, 14, Weight.Regular, soft, SKTextAlign.Center, head.Width - 16);
        }
        else
        {
            var cy = head.MidY;
            DrawMark(ctx, head.Left + 30, cy, active, state, Config.Str("icon"));
            var textLeft = head.Left + 54;
            var maxWidth = head.Right - textLeft - 10;
            ctx.TextMiddle(name, textLeft, cy - 10, 16, Weight.Medium, fg, maxWidth: maxWidth);
            ctx.TextMiddle(value, textLeft, cy + 11, 14, Weight.Regular, soft, maxWidth: maxWidth);
        }

        // The tile's own tap (toggle) covers the head; feature rows have their own targets.
        if (state is not null) ctx.AddHit(head, state.EntityId, ResolveTap(Config, state));

        if (state is null) return;
        var y = head.Bottom;
        foreach (var feature in Features.Supported(Config, state))
        {
            Features.Draw(ctx, new SKRect(rect.Left + 12, y, rect.Right - 12, y + Features.RowHeight), feature, state, active);
            y += Features.RowHeight + Features.Gap;
        }
    }

    /// <summary>HA's icon in a disc: white on an active (black) tile, grey otherwise. A dot when there's no icon.</summary>
    private static void DrawMark(RenderContext ctx, float cx, float cy, bool active, EntityState? state, string? configIcon)
    {
        var t = ctx.Theme;
        ctx.Circle(cx, cy, 18, active ? t.Paper : t.Wash, filled: true);
        var available = state?.IsAvailable ?? false;
        if (ctx.Icon(EntityIcons.For(state, configIcon), cx, cy, 22, available ? t.Ink : t.Rule)) return;
        if (active) ctx.Circle(cx, cy, 7, t.Ink, filled: true);
        else ctx.StateDot(cx, cy, 7, false, available);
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
        var icon = (Config.Bool("show_icon") ?? true) ? EntityIcons.For(state, Config.Str("icon")) : null;
        if (!ctx.Icon(icon, rect.MidX, markY, r * 2.2f, fg))
        {
            ctx.Circle(rect.MidX, markY, r, fg, filled: false, strokeWidth: 3);
            if (active) ctx.Circle(rect.MidX, markY, r * 0.45f, fg, filled: true);
        }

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

/// <summary><c>type: entity</c> and <c>type: sensor</c>: one big value, plus a line graph for <c>sensor</c> with <c>graph: line</c>.</summary>
public sealed class EntityCard(JsonElement config) : Card(config)
{
    private const float GraphHeight = 76;

    public override int DefaultGridColumns => 6;

    private bool HasGraph => Type == "sensor" && Config.Str("graph") == "line" && Config.Str("entity") is not null;

    private double Hours => Math.Clamp(Config.Num("hours_to_show") ?? 24, 0.05, 24 * 14);

    public override IEnumerable<DataNeed> Needs => HasGraph ? [new HistoryNeed([Config.Str("entity")!], Hours)] : [];

    public override float Measure(RenderContext ctx, float width) => HasGraph ? 116 + GraphHeight : 116;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);

        var left = rect.Left + t.Pad;
        var width = rect.Width - 2 * t.Pad;
        var hasIcon = ctx.Icon(EntityIcons.For(state, Config.Str("icon")), rect.Right - t.Pad - 14, rect.Top + 28, 26, t.Soft);
        ctx.TextMiddle(nameOverride ?? state?.FriendlyName ?? entityId ?? "", left, rect.Top + 28, 16, Weight.Medium, t.Soft,
            maxWidth: width - (hasIcon ? 36 : 0));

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

        if (HasGraph)
        {
            var start = ctx.Now.AddHours(-Hours);
            var points = Chart.Numeric(ctx.Data.History(state.EntityId), state, start, ctx.Now);
            var plot = new SKRect(left, rect.Bottom - t.Pad - GraphHeight + 12, rect.Right - t.Pad, rect.Bottom - t.Pad);
            if (ctx.Data.History(state.EntityId) is null)
                ctx.TextMiddle("Loading history…", plot.MidX, plot.MidY, 14, Weight.Regular, t.Soft, SKTextAlign.Center);
            else
                Chart.DrawLines(ctx, plot, [new Chart.Series(state.FriendlyName, points, 0)], start, ctx.Now, labels: false);
        }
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
        var size = Subtitle ? 16f : 22f;
        var cy = rect.MidY + (Subtitle ? 2 : 4);
        var color = Subtitle ? ctx.Theme.Soft : ctx.Theme.Ink;
        var x = rect.Left + 4;
        if (ctx.Icon(Config.Str("icon"), x + size * 0.55f, cy, size * 1.1f, color)) x += size * 1.1f + 8;
        ctx.TextMiddle(text, x, cy, size, Subtitle ? Weight.Medium : Weight.Bold, color, maxWidth: rect.Right - x - 4);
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
