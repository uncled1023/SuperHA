using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: vertical-stack</c>, with its optional <c>title</c>. Normally one block; when it's taller
/// than a page, the layout breaks it between its <see cref="Parts"/> (title, then each card).
/// </summary>
public sealed class VerticalStackCard : Card
{
    private readonly List<Card> _cards;

    public VerticalStackCard(JsonElement config) : base(config)
    {
        _cards = CardFactory.CreateAll(config.Arr("cards"));
        var parts = new List<Card>();
        if (config.Str("title") is { Length: > 0 } title)
        {
            using var doc = JsonDocument.Parse(new JsonObject { ["type"] = "heading", ["heading"] = title }.ToJsonString());
            parts.Add(new HeadingCard(doc.RootElement.Clone()));
        }
        parts.AddRange(_cards);
        Parts = parts;
    }

    public override IEnumerable<Card> Children => _cards;

    /// <summary>The title (as a heading) and the cards, in order: the pieces a page break may fall between.</summary>
    public IReadOnlyList<Card> Parts { get; }

    public override float Measure(RenderContext ctx, float width)
    {
        var heights = Parts.Select(c => c.Measure(ctx, width)).Where(h => h > 0).ToList();
        return heights.Sum() + Math.Max(0, heights.Count - 1) * ctx.Theme.Gap;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var y = rect.Top;
        foreach (var card in Parts)
        {
            var h = card.Measure(ctx, rect.Width);
            if (h <= 0) continue;
            card.Draw(ctx, new SKRect(rect.Left, y, rect.Right, y + h));
            y += h + ctx.Theme.Gap;
        }
    }
}

/// <summary><c>type: horizontal-stack</c>: equal widths, every card as tall as the tallest.</summary>
public sealed class HorizontalStackCard(JsonElement config) : Card(config)
{
    private readonly List<Card> _cards = CardFactory.CreateAll(config.Arr("cards"));

    public override IEnumerable<Card> Children => _cards;

    private float ChildWidth(RenderContext ctx, float width) =>
        (width - Math.Max(0, _cards.Count - 1) * ctx.Theme.Gap) / Math.Max(1, _cards.Count);

    public override float Measure(RenderContext ctx, float width) =>
        _cards.Count == 0 ? 0 : _cards.Max(c => c.Measure(ctx, ChildWidth(ctx, width)));

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var w = ChildWidth(ctx, rect.Width);
        for (var i = 0; i < _cards.Count; i++)
        {
            var x = rect.Left + i * (w + ctx.Theme.Gap);
            _cards[i].Draw(ctx, new SKRect(x, rect.Top, x + w, rect.Bottom));
        }
    }
}

/// <summary><c>type: grid</c>: <c>columns</c> (default 3), <c>square</c> (default true).</summary>
public sealed class GridCard(JsonElement config) : Card(config)
{
    private const float TitleHeight = 40;
    private readonly List<Card> _cards = CardFactory.CreateAll(config.Arr("cards"));

    public override IEnumerable<Card> Children => _cards;

    private int Columns => (int)Math.Clamp(Config.Num("columns") ?? 3, 1, 12);
    private bool Square => Config.Bool("square") ?? true;
    private string? Title => Config.Str("title");

    private float CellWidth(RenderContext ctx, float width) => (width - (Columns - 1) * ctx.Theme.Gap) / Columns;

    private List<float> RowHeights(RenderContext ctx, float width)
    {
        var cw = CellWidth(ctx, width);
        return _cards.Chunk(Columns).Select(row => Square ? cw : row.Max(c => c.Measure(ctx, cw))).ToList();
    }

    public override float Measure(RenderContext ctx, float width)
    {
        var rows = RowHeights(ctx, width);
        return (Title is null ? 0 : TitleHeight) + rows.Sum() + Math.Max(0, rows.Count - 1) * ctx.Theme.Gap;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var y = rect.Top;
        if (Title is { } title)
        {
            ctx.TextMiddle(title, rect.Left + 4, y + TitleHeight / 2, 20, Weight.Bold, maxWidth: rect.Width);
            y += TitleHeight;
        }
        var cw = CellWidth(ctx, rect.Width);
        var heights = RowHeights(ctx, rect.Width);
        for (var i = 0; i < _cards.Count; i++)
        {
            var row = i / Columns;
            var x = rect.Left + (i % Columns) * (cw + ctx.Theme.Gap);
            var top = y + heights.Take(row).Sum() + row * ctx.Theme.Gap;
            _cards[i].Draw(ctx, new SKRect(x, top, x + cw, top + heights[row]));
        }
    }
}

/// <summary>
/// <c>type: conditional</c>: shows its card when the state conditions hold. Conditions about the
/// screen size, the user or the time can't be judged here and count as met.
/// </summary>
public sealed class ConditionalCard(JsonElement config) : Card(config)
{
    private readonly Card _card = CardFactory.Create(config.Obj("card"));

    public override IEnumerable<Card> Children => [_card];

    public override int DefaultGridColumns => _card.GridColumns;

    public override float Measure(RenderContext ctx, float width) =>
        Config.Arr("conditions").All(c => Met(ctx, c)) ? _card.Measure(ctx, width) : 0;

    public override void Draw(RenderContext ctx, SKRect rect) => _card.Draw(ctx, rect);

    public static bool Met(RenderContext ctx, JsonElement condition)
    {
        var kind = condition.Str("condition") ?? "state";
        switch (kind)
        {
            case "and": return condition.Arr("conditions").All(c => Met(ctx, c));
            case "or": return condition.Arr("conditions").Any(c => Met(ctx, c));
            case "state":
            {
                var state = ctx.State(condition.Str("entity"))?.State;
                if (condition.TryGetProperty("state", out var want)) return Matches(state, want);
                if (condition.TryGetProperty("state_not", out var not)) return !Matches(state, not);
                return true;
            }
            case "numeric_state":
            {
                var value = ctx.State(condition.Str("entity"))?.NumericState;
                if (value is null) return false;
                return (condition.Num("above") is not { } above || value > above)
                    && (condition.Num("below") is not { } below || value < below);
            }
            default: return true;
        }
    }

    private static bool Matches(string? actual, JsonElement wanted) => wanted.ValueKind switch
    {
        JsonValueKind.Array => wanted.EnumerateArray().Any(w => w.ToString() == actual),
        _ => wanted.ToString() == actual,
    };
}

/// <summary>
/// Anything we can't draw yet (custom cards, history graphs, energy...). Rather than vanish,
/// it lists the entities it refers to, and says which card it stands in for.
/// </summary>
public sealed class FallbackCard : Card
{
    private readonly EntitiesCard? _rows;
    private readonly string _label;

    public FallbackCard(JsonElement config, string? error = null) : base(config)
    {
        _label = error is null ? $"{(Type.Length == 0 ? "Card" : Type)} — not on e-ink yet" : $"{Type}: {error}";
        var ids = config.FindEntityIds();
        if (ids.Count > 0)
        {
            var node = new JsonObject
            {
                ["type"] = "entities",
                ["entities"] = new JsonArray(ids.Take(12).Select(id => (JsonNode)JsonValue.Create(id)!).ToArray()),
            };
            if (config.Str("title") is { } title) node["title"] = title;
            using var doc = JsonDocument.Parse(node.ToJsonString());
            _rows = new EntitiesCard(doc.RootElement.Clone());
        }
    }

    public override float Measure(RenderContext ctx, float width) => _rows is null ? 56 : _rows.Measure(ctx, width) + 28;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        if (_rows is null)
        {
            ctx.Stroke(rect, ctx.Theme.Rule, 2, ctx.Theme.Radius);
        }
        else
        {
            _rows.Draw(ctx, new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom - 28));
        }
        ctx.TextMiddle(_label, rect.Left + ctx.Theme.Pad, rect.Bottom - 16, 13, Weight.Regular, ctx.Theme.Soft,
            maxWidth: rect.Width - 2 * ctx.Theme.Pad);
    }
}
