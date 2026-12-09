using System.Globalization;

namespace SuperHA.Core.HomeAssistant;

/// <summary>Turns raw entity states into the short text shown on the board.</summary>
public static class StateFormatter
{
    private static readonly HashSet<string> ToggleDomains =
        ["light", "switch", "fan", "input_boolean", "automation", "script", "siren", "humidifier"];

    private static readonly HashSet<string> ActiveStates =
        ["on", "open", "opening", "unlocked", "home", "playing", "heat", "cool", "heat_cool", "auto", "cleaning", "active"];

    public static bool IsToggleable(EntityState s) => ToggleDomains.Contains(s.Domain) && s.IsAvailable;

    /// <summary>Whether the entity is in an "on"-like state, which the board draws filled black.</summary>
    public static bool IsActive(EntityState s) => s.IsAvailable && ActiveStates.Contains(s.State);

    public static string Value(EntityState s)
    {
        if (!s.IsAvailable) return "—";

        if (double.TryParse(s.State, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            var text = Number(number);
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
            "heat_cool" => "Heat/Cool",
            "fan_only" => "Fan",
            _ => Titleize(s.State),
        };
    }

    public static string Number(double number)
    {
        if (Math.Abs(number) < 0.05) number = 0; // never "-0"
        return Math.Abs(number) >= 100 ? number.ToString("0", CultureInfo.CurrentCulture)
                                       : number.ToString("0.#", CultureInfo.CurrentCulture);
    }

    public static string Titleize(string raw) =>
        CultureInfo.CurrentCulture.TextInfo.ToTitleCase(raw.Replace('_', ' '));
}
