using System.Globalization;
using System.Reflection;
using SkiaSharp;

namespace SuperHA.Render.Icons;

/// <summary>
/// Material Design Icons, the icon set Home Assistant uses (<c>mdi:lightbulb</c> etc.), drawn from
/// the embedded webfont so they're identical on the tablet and in the add-on. Loaded on first use.
/// </summary>
public static class Mdi
{
    private static readonly Lazy<(SKTypeface Face, Dictionary<string, string> Glyphs)> Data = new(Load);
    private static readonly Dictionary<float, SKFont> Fonts = new();
    private static readonly object Gate = new();

    public static int Count => Data.Value.Glyphs.Count;

    /// <summary>The glyph for an icon, given as <c>mdi:name</c> or <c>name</c>. Null for other icon sets or unknown names.</summary>
    public static string? Glyph(string? icon)
    {
        if (string.IsNullOrEmpty(icon)) return null;
        var name = icon.StartsWith("mdi:", StringComparison.Ordinal) ? icon[4..] : icon.Contains(':') ? null : icon;
        return name is not null && Data.Value.Glyphs.TryGetValue(name, out var glyph) ? glyph : null;
    }

    public static bool Exists(string? icon) => Glyph(icon) is not null;

    /// <summary>Draws an icon centred on (cx, cy), <paramref name="size"/> units square. Returns false if it's unknown.</summary>
    public static bool Draw(SKCanvas canvas, string? icon, float cx, float cy, float size, SKColor color)
    {
        if (Glyph(icon) is not { } glyph) return false;
        var font = Font(size);
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        font.MeasureText(glyph, out var bounds, paint);
        canvas.DrawText(glyph, cx - bounds.MidX, cy - bounds.MidY, SKTextAlign.Left, font, paint);
        return true;
    }

    private static SKFont Font(float size)
    {
        lock (Gate)
        {
            if (!Fonts.TryGetValue(size, out var font))
                Fonts[size] = font = new SKFont(Data.Value.Face, size) { Edging = SKFontEdging.Antialias };
            return font;
        }
    }

    private static (SKTypeface, Dictionary<string, string>) Load()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var fontStream = assembly.GetManifestResourceStream("SuperHA.Render.Icons.MaterialDesignIcons.ttf")
            ?? throw new InvalidOperationException("Embedded icon font missing.");
        var face = SKTypeface.FromStream(fontStream) ?? throw new InvalidOperationException("Icon font failed to load.");

        var glyphs = new Dictionary<string, string>(8000, StringComparer.Ordinal);
        using var mapStream = assembly.GetManifestResourceStream("SuperHA.Render.Icons.mdi-map.tsv")
            ?? throw new InvalidOperationException("Embedded icon map missing.");
        using var reader = new StreamReader(mapStream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var tab = line.IndexOf('\t');
            if (tab > 0 && int.TryParse(line.AsSpan(tab + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codepoint))
                glyphs[line[..tab]] = char.ConvertFromUtf32(codepoint);
        }
        return (face, glyphs);
    }
}
