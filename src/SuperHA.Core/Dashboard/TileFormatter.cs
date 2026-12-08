using System.Globalization;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Core.Dashboard;

/// <summary>Turns raw entity states into the short text shown on a tile.</summary>
public static class TileFormatter
{
    private static readonly HashSet<string> ToggleDomains =
        ["light", "switch", "fan", "input_boolean", "automation", "script"];

    public static bool IsToggleable(EntityState s) => ToggleDomains.Contains(s.Domain) && s.IsAvailable;

    public static string Value(EntityState s)
    {
        if (!s.IsAvailable) return "—";

        if (double.TryParse(s.State, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            var text = Math.Abs(number) >= 100 ? number.ToString("0", CultureInfo.CurrentCulture)
                                               : number.ToString("0.#", CultureInfo.CurrentCulture);
            return s.Unit is { Length: > 0 } unit ? $"{text} {unit}" : text;
        }

        return s.State switch
        {
            "on" => "On",
            "off" => "Off",
            "open" => "Open",
            "closed" => "Closed",
            "locked" => "Locked",
            "unlocked" => "Unlocked",
            "home" => "Home",
            "not_home" => "Away",
            _ => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.State.Replace('_', ' ')),
        };
    }

    public static string Label(EntityState s, TileConfig? tile) => tile?.Label ?? s.FriendlyName;
}
