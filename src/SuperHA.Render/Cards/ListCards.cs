using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary><c>type: entities</c>: a titled list of rows, with toggles for switch-like entities.</summary>
public sealed class EntitiesCard(JsonElement config) : Card(config)
{
    private const float RowHeight = 44, TitleHeight = 48, DividerHeight = 17, SectionHeight = 40;
    private readonly List<EntityRef> _rows = config.Arr("entities").Select(EntityRef.Parse).ToList();

    private string? Title => Config.Str("title");

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 - (Title is null ? 0 : 4) + (Title is null ? 0 : TitleHeight) + _rows.Sum(RowHeightOf);

    private static float RowHeightOf(EntityRef row) => row.RowType switch
    {
        "divider" => DividerHeight,
        "section" => SectionHeight,
        "custom:multiple-entity-row" => MultipleEntityRowCard.Height,
        _ => RowHeight,
    };

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = rect.Top + t.Pad;

        if (Title is { } title)
        {
            ctx.TextMiddle(title, left, y + 16, 22, Weight.Bold, maxWidth: right - left);
            y += TitleHeight - 4;
        }

        foreach (var row in _rows)
        {
            var h = RowHeightOf(row);
            switch (row.RowType)
            {
                case "divider":
                    ctx.Line(left, y + h / 2, right, y + h / 2, t.Rule, 1.5f);
                    break;
                case "section":
                    ctx.TextMiddle((row.Config.Str("label") ?? "").ToUpperInvariant(), left, y + h / 2 + 4, 14, Weight.Medium, t.Soft);
                    break;
                case "custom:multiple-entity-row":
                    MultipleEntityRowCard.DrawRow(ctx, row.Config, left, right, y + h / 2);
                    break;
                default:
                    DrawEntityRow(ctx, row, left, right, y + h / 2);
                    break;
            }
            y += h;
        }
    }

    private void DrawEntityRow(RenderContext ctx, EntityRef row, float left, float right, float cy)
    {
        var state = ctx.State(row.EntityId);
        var name = row.DisplayName(state);
        if (state is null)
        {
            ctx.TextMiddle(name, left, cy, 17, Weight.Regular, ctx.Theme.Rule, maxWidth: right - left);
            ctx.TextMiddle("not found", right, cy, 15, Weight.Regular, ctx.Theme.Rule, SKTextAlign.Right);
            return;
        }

        string value;
        float valueWidth;
        if (row.RowType == "attribute" && row.Config.Str("attribute") is { } attr)
        {
            value = AttributeText(state, attr) + (row.Config.Str("suffix") is { } suffix ? " " + suffix : "");
            valueWidth = ctx.Measure(value, 17, Weight.Medium);
            ctx.TextMiddle(value, right, cy, 17, Weight.Medium, align: SKTextAlign.Right);
        }
        else if (StateFormatter.IsToggleable(state) || state is { Domain: "light" or "switch" or "fan" or "input_boolean" })
        {
            valueWidth = 40;
            ctx.Toggle(right, cy, state.State == "on", state.IsAvailable);
        }
        else
        {
            value = StateFormatter.Value(state);
            valueWidth = Math.Min(ctx.Measure(value, 17, Weight.Medium), (right - left) * 0.5f);
            ctx.TextMiddle(value, right, cy, 17, Weight.Medium, align: SKTextAlign.Right, maxWidth: (right - left) * 0.5f);
        }

        if (!ctx.Icon(EntityIcons.For(state, row.Config.Str("icon")), left + 11, cy, 24, state.IsAvailable ? ctx.Theme.Ink : ctx.Theme.Rule))
            ctx.StateDot(left + 9, cy, 9, StateFormatter.IsActive(state), state.IsAvailable);
        ctx.TextMiddle(name, left + 30, cy, 17, maxWidth: right - left - 30 - valueWidth - 12);
        ctx.AddHit(new SKRect(left, cy - RowHeight / 2, right, cy + RowHeight / 2), state.EntityId, ResolveTap(row.Config, state));
    }

    private static string AttributeText(EntityState s, string attribute) =>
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

/// <summary><c>type: glance</c>: a compact grid of name-over-value cells.</summary>
public sealed class GlanceCard(JsonElement config) : Card(config)
{
    private const float CellHeight = 72, TitleHeight = 44;
    private readonly List<EntityRef> _items = config.Arr("entities").Select(EntityRef.Parse).ToList();

    private int Columns => (int)Math.Clamp(Config.Num("columns") ?? Math.Min(_items.Count, 5), 1, 12);
    private string? Title => Config.Str("title");

    public override float Measure(RenderContext ctx, float width)
    {
        var rows = (int)Math.Ceiling(_items.Count / (double)Columns);
        return ctx.Theme.Pad * 2 + (Title is null ? 0 : TitleHeight) + rows * CellHeight;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var top = rect.Top + t.Pad;
        if (Title is { } title)
        {
            ctx.TextMiddle(title, rect.Left + t.Pad, top + 14, 22, Weight.Bold, maxWidth: rect.Width - 2 * t.Pad);
            top += TitleHeight;
        }

        var showName = Config.Bool("show_name") ?? true;
        var showState = Config.Bool("show_state") ?? true;
        var cellWidth = (rect.Width - 2 * t.Pad) / Columns;
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var state = ctx.State(item.EntityId);
            var cx = rect.Left + t.Pad + (i % Columns + 0.5f) * cellWidth;
            var cy = top + (i / Columns) * CellHeight;
            var active = state is not null && StateFormatter.IsActive(state);

            var icon = (Config.Bool("show_icon") ?? true) ? EntityIcons.For(state, item.Config.Str("icon")) : null;
            if (!ctx.Icon(icon, cx, cy + 12, 24, state?.IsAvailable ?? false ? ctx.Theme.Ink : ctx.Theme.Rule))
                ctx.StateDot(cx, cy + 12, 8, active, state?.IsAvailable ?? false);
            if (showName)
                ctx.TextMiddle(item.DisplayName(state), cx, cy + 36, 14, Weight.Regular, t.Soft, SKTextAlign.Center, cellWidth - 8);
            if (showState)
                ctx.TextMiddle(state is null ? "—" : StateFormatter.Value(state), cx, cy + 58, 17, Weight.Bold, align: SKTextAlign.Center, maxWidth: cellWidth - 8);
            if (state is not null)
                ctx.AddHit(new SKRect(cx - cellWidth / 2, cy, cx + cellWidth / 2, cy + CellHeight), state.EntityId, ResolveTap(item.Config, state));
        }
    }
}
