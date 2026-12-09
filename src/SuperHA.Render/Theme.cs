using System.Reflection;
using SkiaSharp;

namespace SuperHA.Render;

public enum Weight { Regular = 400, Medium = 550, Bold = 700 }

/// <summary>
/// Fonts and the black-and-white palette. The font is embedded, never taken from the OS,
/// so the tablet and the add-on preview produce the same glyphs.
/// </summary>
public sealed class Theme
{
    public static Theme Default { get; } = new();

    public SKColor Ink { get; } = SKColors.Black;
    public SKColor Paper { get; } = SKColors.White;
    // The Supernote panel shows mid and light greys much paler than a monitor does: on a Nomad,
    // #E2 is indistinguishable from white and #BB is faint. These values are picked to stay
    // visible on the panel (see DashboardRenderer.SnapToEinkGreys, which mimics it in the preview).

    /// <summary>Secondary text.</summary>
    public SKColor Soft { get; } = new(0x4A, 0x4A, 0x4A);
    /// <summary>Thin dividers and unavailable marks.</summary>
    public SKColor Rule { get; } = new(0x88, 0x88, 0x88);
    /// <summary>Light fills: gauge and thermostat tracks, the disc behind a tile's mark.</summary>
    public SKColor Wash { get; } = new(0xB4, 0xB4, 0xB4);

    // Layout units: 1 unit = 2 px on Supernote (≈ one CSS px on a phone), so HA's sizes carry over.
    public float Gap => 8;
    public float Pad => 16;
    public float Radius => 12;
    public float Border => 1.5f;

    private readonly Dictionary<Weight, SKTypeface> _faces = new();
    private readonly Dictionary<(Weight, float), SKFont> _fonts = new();
    private readonly object _gate = new();

    private Theme()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SuperHA.Render.Fonts.Figtree.ttf")
            ?? throw new InvalidOperationException("Embedded font missing.");
        var variable = SKTypeface.FromStream(stream) ?? throw new InvalidOperationException("Font failed to load.");
        foreach (var weight in Enum.GetValues<Weight>())
        {
            // Figtree is a variable font whose default instance is Light (300), too thin for e-ink.
            var axis = new SKFontVariationPositionCoordinate { Axis = Tag("wght"), Value = (float)weight };
            _faces[weight] = variable.Clone([axis]) ?? variable;
        }
    }

    public SKFont Font(float size, Weight weight = Weight.Regular)
    {
        lock (_gate)
        {
            if (_fonts.TryGetValue((weight, size), out var font)) return font;
            font = new SKFont(_faces[weight], size) { Subpixel = true, Edging = SKFontEdging.Antialias };
            _fonts[(weight, size)] = font;
            return font;
        }
    }

    private static uint Tag(string t) => (uint)(t[0] << 24 | t[1] << 16 | t[2] << 8 | t[3]);
}
