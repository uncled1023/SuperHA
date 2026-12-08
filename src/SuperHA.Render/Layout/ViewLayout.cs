using SkiaSharp;
using SuperHA.Render.Cards;

namespace SuperHA.Render.Layout;

/// <summary>
/// Places a view's cards the way HA would at this width: masonry columns, sections with a
/// 12-column grid inside each, or a single panel card. Returns true if content didn't fit.
/// </summary>
public static class ViewLayout
{
    private const float MasonryColumnWidth = 300, SectionColumnWidth = 320;

    public static bool Draw(RenderContext ctx, View view, SKRect area)
    {
        ctx.Canvas.Save();
        ctx.Canvas.ClipRect(area);
        var bottom = view.Type switch
        {
            ViewType.Panel => DrawPanel(ctx, view, area),
            ViewType.Sections => DrawSections(ctx, view, area),
            _ => DrawMasonry(ctx, view, area),
        };
        ctx.Canvas.Restore();
        return bottom > area.Bottom + 0.5f;
    }

    public static int ColumnCount(float width, float minColumnWidth, int max) =>
        Math.Clamp((int)(width / minColumnWidth), 1, max);

    private static float DrawPanel(RenderContext ctx, View view, SKRect area)
    {
        if (view.Cards.Count == 0) return area.Top;
        view.Cards[0].Draw(ctx, area);
        return area.Bottom;
    }

    private static float DrawMasonry(RenderContext ctx, View view, SKRect area)
    {
        var gap = ctx.Theme.Gap;
        var columns = ColumnCount(area.Width, MasonryColumnWidth, view.MaxColumns);
        var colWidth = (area.Width - (columns - 1) * gap) / columns;
        var heights = new float[columns];

        foreach (var card in view.Cards)
        {
            var h = card.Measure(ctx, colWidth);
            if (h <= 0) continue;
            var col = Array.IndexOf(heights, heights.Min());
            var x = area.Left + col * (colWidth + gap);
            var y = area.Top + heights[col];
            if (y < area.Bottom) card.Draw(ctx, new SKRect(x, y, x + colWidth, y + h));
            heights[col] += h + gap;
        }
        return area.Top + heights.Max() - gap;
    }

    private static float DrawSections(RenderContext ctx, View view, SKRect area)
    {
        var gap = ctx.Theme.Gap * 2;
        var columns = ColumnCount(area.Width, SectionColumnWidth, view.MaxColumns);
        var colWidth = (area.Width - (columns - 1) * gap) / columns;

        // HA packs sections masonry-style (each spans grid rows by its height), so a section goes
        // into whichever column(s) currently end highest. Screen space is precious on a tablet.
        var heights = new float[columns];
        foreach (var section in view.Sections)
        {
            var span = Math.Min(section.ColumnSpan, columns);
            var width = span * colWidth + (span - 1) * gap;
            var h = DrawSection(ctx, section, 0, 0, width, draw: false);
            if (h <= 0) continue;

            var best = 0;
            for (var c = 1; c + span <= columns; c++)
                if (heights.Skip(c).Take(span).Max() < heights.Skip(best).Take(span).Max()) best = c;
            var y = area.Top + heights.Skip(best).Take(span).Max();
            var x = area.Left + best * (colWidth + gap);
            if (y < area.Bottom) DrawSection(ctx, section, x, y, width, draw: true);
            for (var c = best; c < best + span; c++) heights[c] = y - area.Top + h + gap;
        }
        return area.Top + heights.Max() - gap;
    }

    /// <summary>Packs a section's cards into rows of 12 grid columns.</summary>
    private static float DrawSection(RenderContext ctx, Section section, float left, float top, float width, bool draw)
    {
        var gap = ctx.Theme.Gap;
        var unit = (width + gap) / 12; // one grid column plus its gap
        var y = top;
        var row = new List<(Card Card, int Cols, float Height)>();

        void Flush()
        {
            if (row.Count == 0) return;
            var h = row.Max(r => r.Height);
            var x = left;
            foreach (var (card, cols, _) in row)
            {
                var w = cols * unit - gap;
                if (draw) card.Draw(ctx, new SKRect(x, y, x + w, y + h));
                x += cols * unit;
            }
            y += h + gap;
            row.Clear();
        }

        var used = 0;
        foreach (var card in section.Cards)
        {
            var cols = card.GridColumns;
            var h = card.Measure(ctx, cols * unit - gap);
            if (h <= 0) continue;
            if (used + cols > 12) { Flush(); used = 0; }
            row.Add((card, cols, h));
            used += cols;
        }
        Flush();
        return Math.Max(0, y - top - gap);
    }
}
