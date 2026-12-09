using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>custom:vertical-stack-in-card</c> (and <c>horizontal: true</c>): its cards share one frame,
/// drawn without their own borders or gaps, under an optional <c>title</c>.
/// </summary>
public sealed class StackInCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 44;
    private readonly List<Card> _cards = CardFactory.CreateAll(config.Arr("cards"));

    public override IEnumerable<Card> Children => _cards;

    private bool Horizontal => Config.Bool("horizontal") == true;
    private string? Title => Config.Str("title");

    private float ChildWidth(float width) => Horizontal ? width / Math.Max(1, _cards.Count) : width;

    public override float Measure(RenderContext ctx, float width)
    {
        var heights = _cards.Select(c => c.Measure(ctx, ChildWidth(width))).Where(h => h > 0).ToList();
        var body = Horizontal ? heights.DefaultIfEmpty(0).Max() : heights.Sum();
        return body + (Title is null ? 0 : TitleHeight);
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        ctx.CardFrame(rect);
        var y = rect.Top;
        if (Title is { } title)
        {
            ctx.TextMiddle(title, rect.Left + ctx.Theme.Pad, y + TitleHeight / 2 + 4, 22, Weight.Bold, maxWidth: rect.Width - 2 * ctx.Theme.Pad);
            y += TitleHeight;
        }

        var was = ctx.Frameless;
        ctx.Frameless = true;
        ctx.Canvas.Save();
        ctx.Canvas.ClipRoundRect(new SKRoundRect(rect, ctx.Theme.Radius), antialias: true);
        var x = rect.Left;
        var width = ChildWidth(rect.Width);
        foreach (var card in _cards)
        {
            var h = card.Measure(ctx, width);
            if (h <= 0) continue;
            if (Horizontal)
            {
                card.Draw(ctx, new SKRect(x, y, x + width, rect.Bottom));
                x += width;
            }
            else
            {
                card.Draw(ctx, new SKRect(rect.Left, y, rect.Right, y + h));
                y += h;
            }
        }
        ctx.Canvas.Restore();
        ctx.Frameless = was;
        ctx.Stroke(rect, ctx.Theme.Ink, ctx.Theme.Border, ctx.Theme.Radius); // redraw the border over children
    }
}

/// <summary>
/// <c>custom:multiple-entity-row</c>: an entity row with extra values (other entities or
/// attributes) in small labelled columns, the main state last. Works as an <c>entities</c> row
/// and, as some dashboards use it, as a card of its own.
/// </summary>
public sealed class MultipleEntityRowCard(JsonElement config) : Card(config)
{
    public const float Height = 56;

    public override int DefaultGridColumns => 12;

    public override float Measure(RenderContext ctx, float width) => Height;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        ctx.CardFrame(rect);
        DrawRow(ctx, Config, rect.Left + ctx.Theme.Pad, rect.Right - ctx.Theme.Pad, rect.MidY);
    }

    /// <summary>Draws the row centred on <paramref name="cy"/> between <paramref name="left"/> and <paramref name="right"/>.</summary>
    public static void DrawRow(RenderContext ctx, JsonElement row, float left, float right, float cy)
    {
        var t = ctx.Theme;
        var main = ctx.State(row.Str("entity"));

        // Columns from the right: main state (unless show_state: false), then the extra entities in reverse.
        var columns = new List<(string Label, string Value)>();
        foreach (var e in row.Arr("entities"))
        {
            // An extra without its own entity reads an attribute of the main one.
            var state = e.Str("entity") is { } id ? ctx.State(id) : main;
            var name = e.Str("name") ?? state?.FriendlyName ?? e.Str("entity") ?? "";
            if (state is null)
            {
                columns.Add((name, "—"));
                continue;
            }
            var value = e.Str("attribute") is { } attr ? AttributeValue(state, attr) : StateFormatter.Value(state);
            if (e.Str("unit") is { } unit && e.Str("attribute") is not null) value += " " + unit;
            columns.Add((name, value));
        }
        if (row.Bool("show_state") != false) columns.Add(("", main is null ? "not found" : StateFormatter.Value(main)));

        var x = right;
        foreach (var (label, value) in Enumerable.Reverse(columns))
        {
            var width = Math.Max(ctx.Measure(value, 15, Weight.Bold), ctx.Measure(label, 12)) ;
            width = Math.Min(width, (right - left) * 0.3f);
            var colCenter = x - width / 2;
            if (label.Length > 0)
            {
                ctx.TextMiddle(label, colCenter, cy - 9, 12, Weight.Regular, t.Soft, SKTextAlign.Center, width);
                ctx.TextMiddle(value, colCenter, cy + 9, 15, Weight.Bold, align: SKTextAlign.Center, maxWidth: width);
            }
            else ctx.TextMiddle(value, colCenter, cy, 15, Weight.Bold, align: SKTextAlign.Center, maxWidth: width);
            x -= width + 18;
        }

        var nameLeft = left;
        if (ctx.Icon(EntityIcons.For(main, row.Str("icon")), left + 11, cy, 24, main?.IsAvailable == true ? t.Ink : t.Rule)) nameLeft += 30;
        ctx.TextMiddle(row.Str("name") ?? main?.FriendlyName ?? row.Str("entity") ?? "", nameLeft, cy, 16, Weight.Regular,
            main is null ? t.Rule : null, maxWidth: Math.Max(20, x - nameLeft));
    }

    private static string AttributeValue(EntityState s, string attribute) =>
        s.Attributes.TryGetValue(attribute, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.Number => StateFormatter.Number(v.GetDouble()),
                JsonValueKind.String => v.GetString() ?? "",
                JsonValueKind.True => "Yes",
                JsonValueKind.False => "No",
                _ => v.ToString(),
            }
            : "—";
}

/// <summary>
/// <c>custom:banner-card</c>: a black band with the heading (text, and <c>mdi:</c> icons when the
/// heading is a list) and, optionally, its <c>entities</c> as labelled values underneath.
/// </summary>
public sealed class BannerCard(JsonElement config) : Card(config)
{
    private const float HeadingHeight = 64, EntitiesHeight = 58;

    private List<string> HeadingParts =>
        Config.TryGetProperty("heading", out var h) && h.ValueKind == JsonValueKind.Array
            ? h.EnumerateArray().Select(x => x.GetString()).OfType<string>().ToList()
            : Config.Str("heading") is { } single ? [single] : [];

    private List<EntityRef> Entities => Config.Arr("entities").Select(EntityRef.Parse).Where(e => e.EntityId is not null).ToList();

    public override float Measure(RenderContext ctx, float width) => HeadingHeight + (Entities.Count > 0 ? EntitiesHeight : 0);

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.Fill(rect, t.Ink, ctx.Frameless ? 0 : t.Radius);

        // Heading: icons and text in one centred line.
        var parts = HeadingParts;
        var widths = parts.Select(p => Mdi.Exists(p) ? 30f : ctx.Measure(p, 24, Weight.Bold)).ToList();
        var total = widths.Sum() + Math.Max(0, parts.Count - 1) * 10;
        var x = rect.MidX - total / 2;
        var cy = rect.Top + HeadingHeight / 2;
        for (var i = 0; i < parts.Count; i++)
        {
            if (Mdi.Exists(parts[i])) ctx.Icon(parts[i], x + 15, cy, 30, t.Paper);
            else ctx.TextMiddle(parts[i], x, cy, 24, Weight.Bold, t.Paper, maxWidth: rect.Right - x - 8);
            x += widths[i] + 10;
        }

        var entities = Entities;
        if (entities.Count == 0) return;
        var columns = Math.Min(entities.Count, 4);
        var colWidth = rect.Width / columns;
        for (var i = 0; i < Math.Min(entities.Count, columns); i++)
        {
            var state = ctx.State(entities[i].EntityId);
            var colX = rect.Left + colWidth * (i + 0.5f);
            ctx.TextMiddle(entities[i].DisplayName(state), colX, rect.Top + HeadingHeight + 12, 12, Weight.Regular, t.Paper, SKTextAlign.Center, colWidth - 8);
            ctx.TextMiddle(state is null ? "—" : StateFormatter.Value(state), colX, rect.Top + HeadingHeight + 34, 17, Weight.Bold, t.Paper,
                SKTextAlign.Center, colWidth - 8);
        }
    }
}
