using System.Text.Json;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Tests;

public class IconTests
{
    private static EntityState State(string id, string state, string? deviceClass = null, string? icon = null)
    {
        var attributes = new Dictionary<string, JsonElement>();
        if (deviceClass is not null) attributes["device_class"] = JsonSerializer.SerializeToElement(deviceClass);
        if (icon is not null) attributes["icon"] = JsonSerializer.SerializeToElement(icon);
        return new EntityState { EntityId = id, State = state, Attributes = attributes };
    }

    [Fact]
    public void IconFont_Loads_WithTheFullSet()
    {
        Assert.True(Mdi.Count > 7000);
        Assert.NotNull(Mdi.Glyph("mdi:lightbulb"));
        Assert.NotNull(Mdi.Glyph("lightbulb"));
        Assert.Null(Mdi.Glyph("mdi:no-such-icon"));
        Assert.Null(Mdi.Glyph("hass:lightbulb")); // other icon sets aren't available
    }

    [Theory]
    [InlineData("light.a", "on", null, "mdi:lightbulb")]
    [InlineData("light.a", "off", null, "mdi:lightbulb-outline")]
    [InlineData("binary_sensor.d", "on", "door", "mdi:door-open")]
    [InlineData("cover.g", "closed", "garage", "mdi:garage")]
    [InlineData("sensor.t", "21", "temperature", "mdi:thermometer")]
    [InlineData("sensor.b", "47", "battery", "mdi:battery-50")]
    [InlineData("person.a", "not_home", null, "mdi:account-arrow-right")]
    [InlineData("alarm_control_panel.h", "armed_home", null, "mdi:shield-home")]
    public void Defaults_FollowHa(string id, string state, string? deviceClass, string expected) =>
        Assert.Equal(expected, EntityIcons.For(State(id, state, deviceClass)));

    [Fact]
    public void CardIcon_BeatsEntityIcon_BeatsDefault()
    {
        var withOwn = State("light.a", "on", icon: "mdi:ceiling-light");
        Assert.Equal("mdi:ceiling-light", EntityIcons.For(withOwn));
        Assert.Equal("mdi:lamp", EntityIcons.For(withOwn, "mdi:lamp"));
    }

    /// <summary>Every name the defaults can produce must exist in the font, or that entity silently gets a dot.</summary>
    [Fact]
    public void EveryDefaultIcon_ExistsInTheFont()
    {
        string[] domains =
        [
            "light", "switch", "input_boolean", "fan", "lock", "cover", "binary_sensor", "sensor", "person", "device_tracker",
            "climate", "water_heater", "humidifier", "media_player", "alarm_control_panel", "scene", "script", "automation",
            "button", "input_button", "input_number", "number", "input_select", "select", "input_text", "text",
            "input_datetime", "calendar", "camera", "vacuum", "lawn_mower", "update", "zone", "timer", "counter", "remote",
            "siren", "valve", "sun", "weather", "event",
        ];
        string?[] deviceClasses =
        [
            null, "outlet", "tv", "garage", "door", "gate", "window", "blind", "shade", "curtain", "garage_door", "opening",
            "motion", "occupancy", "presence", "moisture", "smoke", "gas", "carbon_monoxide", "battery", "connectivity",
            "plug", "power", "lock", "problem", "safety", "temperature", "humidity", "apparent_power", "reactive_power",
            "energy", "illuminance", "pressure", "atmospheric_pressure", "carbon_dioxide", "pm25", "pm10", "pm1", "voltage",
            "current", "water", "timestamp", "date", "duration", "signal_strength", "monetary", "distance", "speed",
            "wind_speed", "precipitation", "precipitation_intensity", "volatile_organic_compounds", "data_rate", "data_size",
        ];
        string[] states =
        [
            "on", "off", "open", "closed", "opening", "locked", "unlocked", "jammed", "home", "not_home", "playing", "standby",
            "armed_home", "armed_away", "armed_night", "armed_vacation", "disarmed", "triggered", "pending",
            "above_horizon", "below_horizon", "sunny", "clear-night", "partlycloudy", "cloudy", "rainy", "pouring", "snowy",
            "snowy-rainy", "fog", "hail", "lightning", "lightning-rainy", "windy", "exceptional",
            "0", "4", "12", "47", "88", "100", "unknown",
        ];

        var missing = new SortedSet<string>();
        foreach (var domain in domains)
        foreach (var dc in deviceClasses)
        foreach (var st in states)
            if (EntityIcons.For(State($"{domain}.x", st, dc)) is { } icon && !Mdi.Exists(icon))
                missing.Add(icon);

        Assert.Empty(missing);
    }
}
