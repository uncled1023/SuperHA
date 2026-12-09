using System.Text.Json;
using SuperHA.Render.Cards;

namespace SuperHA.Render.Layout;

/// <summary>A parsed Lovelace dashboard config: <c>{title, views: [...]}</c>.</summary>
public sealed class Dashboard
{
    public string? Title { get; private init; }
    public IReadOnlyList<View> Views { get; private init; } = [];

    /// <summary>Set when the dashboard is strategy-generated (HA builds it on the fly; there's no config to draw).</summary>
    public string? Strategy { get; private init; }

    /// <summary>
    /// The view index for a URL segment as HA uses it: a view's <c>path</c>, or its index.
    /// Unknown or missing means the first view.
    /// </summary>
    public int FindView(string? pathOrIndex)
    {
        if (string.IsNullOrEmpty(pathOrIndex)) return 0;
        for (var i = 0; i < Views.Count; i++)
            if (string.Equals(Views[i].Path, pathOrIndex, StringComparison.Ordinal)) return i;
        return int.TryParse(pathOrIndex, out var index) && index >= 0 && index < Views.Count ? index : 0;
    }

    public static Dashboard Parse(JsonElement config) => new()
    {
        Title = config.Str("title"),
        Strategy = config.Obj("strategy").Str("type"),
        Views = config.Arr("views").Select(View.Parse).ToList(),
    };
}

public enum ViewType { Masonry, Sections, Panel, Sidebar }

public sealed class View
{
    public string? Title { get; private init; }
    public string? Path { get; private init; }
    /// <summary>The view's <c>mdi:</c> icon; HA shows it in the tab instead of the title when set.</summary>
    public string? Icon { get; private init; }
    public ViewType Type { get; private init; }
    public int MaxColumns { get; private init; }
    public IReadOnlyList<Card> Cards { get; private init; } = [];
    public IReadOnlyList<Section> Sections { get; private init; } = [];
    public string? Strategy { get; private init; }

    /// <summary>The view's raw Lovelace config.</summary>
    public JsonElement Config { get; private init; }

    /// <summary>
    /// Entities whose state changes show on this view: every entity its config names, plus the ones
    /// cards find for themselves (an area's devices). Changes to anything else needn't cost a redraw.
    /// </summary>
    public HashSet<string> WatchedEntities(RenderData data)
    {
        var set = Config.FindEntityIds().ToHashSet();
        foreach (var card in AllCards()) set.UnionWith(card.ExtraEntities(data));
        return set;
    }

    /// <summary>Every card in the view, including those inside stacks, grids and sections.</summary>
    public IEnumerable<Card> AllCards()
    {
        var stack = new Stack<Card>(Cards.Concat(Sections.SelectMany(s => s.Cards)).Reverse());
        while (stack.Count > 0)
        {
            var card = stack.Pop();
            yield return card;
            foreach (var child in card.Children.Reverse()) stack.Push(child);
        }
    }

    public static View Parse(JsonElement v)
    {
        var type = v.Str("type") switch
        {
            "sections" => ViewType.Sections,
            "panel" => ViewType.Panel,
            "sidebar" => ViewType.Sidebar,
            _ => ViewType.Masonry,
        };
        return new View
        {
            Title = v.Str("title"),
            Path = v.Str("path"),
            Icon = v.Str("icon"),
            Type = type,
            MaxColumns = (int)Math.Clamp(v.Num("max_columns") ?? 4, 1, 10),
            Cards = CardFactory.CreateAll(v.Arr("cards")),
            Sections = v.Arr("sections").Select(Section.Parse).ToList(),
            Strategy = v.Obj("strategy").Str("type"),
            Config = v.Clone(),
        };
    }
}

/// <summary>A section in a sections view: its own 12-column grid of cards.</summary>
public sealed class Section
{
    public int ColumnSpan { get; private init; } = 1;
    public IReadOnlyList<Card> Cards { get; private init; } = [];

    public static Section Parse(JsonElement s) => new()
    {
        ColumnSpan = (int)Math.Clamp(s.Num("column_span") ?? 1, 1, 4),
        Cards = CardFactory.CreateAll(s.Arr("cards")),
    };
}
