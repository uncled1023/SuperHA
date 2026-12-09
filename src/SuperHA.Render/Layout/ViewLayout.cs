using SkiaSharp;
using SuperHA.Render.Cards;

namespace SuperHA.Render.Layout;

/// <summary>A card and where it goes, in content coordinates (0,0 = top-left of page 1).</summary>
public sealed record Placed(Card Card, SKRect Rect);

/// <param name="Height">Bottom of the lowest card.</param>
/// <param name="PageHeight">Height of one page; page n covers [n·PageHeight, (n+1)·PageHeight).</param>
public sealed record Arrangement(IReadOnlyList<Placed> Cards, float Height, float PageHeight)
{
    public int Pages => Math.Max(1, (int)Math.Ceiling((Height - 0.5f) / PageHeight));
}

/// <summary>
/// Places a view's cards the way HA would at this width (masonry columns, sections with a
/// 12-column grid inside each, or one panel card), cut into screen-sized pages. E-ink can't
/// scroll smoothly, so a card that would straddle a page break moves to the next page instead,
/// and a section heading moves with the row it introduces.
/// </summary>
public static class ViewLayout
{
    private const float MasonryColumnWidth = 300, SectionColumnWidth = 320;

    public static int ColumnCount(float width, float minColumnWidth, int max) =>
        Math.Clamp((int)(width / minColumnWidth), 1, max);

    public static Arrangement Arrange(RenderContext ctx, View view, float width, float pageHeight)
    {
        var placed = new List<Placed>();
        var height = view.Type switch
        {
            ViewType.Panel => ArrangePanel(view, width, pageHeight, placed),
            ViewType.Sections => ArrangeSections(ctx, view, width, pageHeight, placed),
            _ => ArrangeMasonry(ctx, view, width, pageHeight, placed),
        };
        return new Arrangement(placed, height, pageHeight);
    }

    /// <summary>Draws one page of an arrangement into <paramref name="area"/>.</summary>
    public static void DrawPage(RenderContext ctx, Arrangement arrangement, SKRect area, int page)
    {
        var top = page * arrangement.PageHeight;
        var bottom = top + arrangement.PageHeight;
        ctx.Canvas.Save();
        ctx.Canvas.ClipRect(area);
        ctx.Canvas.Translate(area.Left, area.Top - top);
        foreach (var (card, rect) in arrangement.Cards)
            if (rect.Bottom > top && rect.Top < bottom) card.Draw(ctx, rect);
        ctx.Canvas.Restore();
    }

    /// <summary>
    /// Where a block of height <paramref name="h"/> wanting to start at <paramref name="y"/> goes:
    /// there, or at the top of the next page if it would cross a page break. Blocks taller than a
    /// page stay put (they get split; nothing better is possible).
    /// </summary>
    private static int PageOf(float y, float pageHeight) => (int)MathF.Floor(y / pageHeight + 0.0001f);

    public static float Fit(float y, float h, float pageHeight)
    {
        if (h > pageHeight) return y;
        var pageEnd = (MathF.Floor(y / pageHeight + 0.0001f) + 1) * pageHeight;
        return y + h > pageEnd + 0.5f ? pageEnd : y;
    }

    private static float ArrangePanel(View view, float width, float pageHeight, List<Placed> placed)
    {
        if (view.Cards.Count == 0) return 0;
        placed.Add(new Placed(view.Cards[0], new SKRect(0, 0, width, pageHeight)));
        return pageHeight;
    }

    private static float ArrangeMasonry(RenderContext ctx, View view, float width, float pageHeight, List<Placed> placed)
    {
        var gap = ctx.Theme.Gap;
        var columns = ColumnCount(width, MasonryColumnWidth, view.MaxColumns);
        var colWidth = (width - (columns - 1) * gap) / columns;
        var next = new float[columns]; // next free y per column

        foreach (var card in view.Cards)
        {
            var h = card.Measure(ctx, colWidth);
            if (h <= 0) continue;
            var col = Array.IndexOf(next, next.Min());
            var y = Fit(next[col], h, pageHeight);
            var x = col * (colWidth + gap);
            placed.Add(new Placed(card, new SKRect(x, y, x + colWidth, y + h)));
            next[col] = y + h + gap;
        }
        return Math.Max(0, next.Max() - gap);
    }

    private static float ArrangeSections(RenderContext ctx, View view, float width, float pageHeight, List<Placed> placed)
    {
        var gap = ctx.Theme.Gap * 2;
        var columns = ColumnCount(width, SectionColumnWidth, view.MaxColumns);
        var colWidth = (width - (columns - 1) * gap) / columns;

        // HA packs sections masonry-style, so a section goes into whichever column(s) end highest.
        var next = new float[columns];
        foreach (var section in view.Sections)
        {
            var span = Math.Min(section.ColumnSpan, columns);
            var best = 0;
            for (var c = 1; c + span <= columns; c++)
                if (next.Skip(c).Take(span).Max() < next.Skip(best).Take(span).Max()) best = c;
            var top = next.Skip(best).Take(span).Max();
            var x = best * (colWidth + gap);
            var bottom = ArrangeSection(ctx, section, x, top, span * colWidth + (span - 1) * gap, pageHeight, placed);
            if (bottom <= top) continue; // nothing visible in it
            for (var c = best; c < best + span; c++) next[c] = bottom + gap;
        }
        return Math.Max(0, next.Max() - gap);
    }

    /// <summary>Packs a section's cards into rows of 12 grid columns. Returns the section's bottom.</summary>
    private static float ArrangeSection(RenderContext ctx, Section section, float left, float top, float width, float pageHeight,
        List<Placed> placed)
    {
        var gap = ctx.Theme.Gap;
        var unit = (width + gap) / 12; // one grid column plus its gap

        // Build rows first.
        var rows = new List<List<(Card Card, int Cols, float Height)>>();
        var row = new List<(Card Card, int Cols, float Height)>();
        var used = 0;
        foreach (var card in section.Cards)
        {
            var cols = card.GridColumns;
            var h = card.Measure(ctx, cols * unit - gap);
            if (h <= 0) continue;
            if (used + cols > 12 && row.Count > 0) { rows.Add(row); row = []; used = 0; }
            row.Add((card, cols, h));
            used += cols;
        }
        if (row.Count > 0) rows.Add(row);
        if (rows.Count == 0) return top;

        var y = top;
        (int Start, int Count, float Height)? headingRow = null; // last row, if it was only headings
        foreach (var r in rows)
        {
            var h = r.Max(c => c.Height);
            var at = Fit(y, h, pageHeight);

            // Keep a heading with what follows: if this row lands on a later page than the heading
            // (pushed there, or simply starting past the break), take the heading along.
            if (headingRow is { } hr && hr.Height + gap + h <= pageHeight
                && PageOf(at, pageHeight) > PageOf(placed[hr.Start].Rect.Top, pageHeight))
            {
                var headingTop = PageOf(at, pageHeight) * pageHeight;
                var shift = headingTop - placed[hr.Start].Rect.Top;
                for (var i = hr.Start; i < hr.Start + hr.Count; i++)
                {
                    var p = placed[i];
                    placed[i] = p with { Rect = SKRect.Create(p.Rect.Left, p.Rect.Top + shift, p.Rect.Width, p.Rect.Height) };
                }
                at = Fit(headingTop + hr.Height + gap, h, pageHeight);
            }

            var start = placed.Count;
            var x = left;
            foreach (var (card, cols, cardHeight) in r)
            {
                // Each card keeps its own height, top-aligned like HA's grid (a tile beside a taller
                // tile-with-features isn't stretched); the row is as tall as its tallest card.
                var w = cols * unit - gap;
                placed.Add(new Placed(card, new SKRect(x, at, x + w, at + cardHeight)));
                x += cols * unit;
            }
            headingRow = r.All(c => c.Card is HeadingCard) ? (start, r.Count, h) : null;
            y = at + h + gap;
        }
        return y - gap;
    }
}
