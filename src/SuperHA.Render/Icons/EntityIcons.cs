using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Icons;

/// <summary>
/// Which icon an entity gets, following Home Assistant: the card's <c>icon</c>, then the entity's
/// own <c>icon</c> attribute, then HA's defaults by domain, device class and state.
/// </summary>
public static class EntityIcons
{
    public static string? For(EntityState? state, string? configIcon = null)
    {
        if (configIcon is { Length: > 0 }) return configIcon;
        if (state is null) return null;
        if (state.GetString("icon") is { Length: > 0 } own) return own;
        var icon = Default(state);
        return icon is null ? null : "mdi:" + icon;
    }

    private static string? Default(EntityState s)
    {
        var on = s.State == "on";
        var dc = s.GetString("device_class");
        return s.Domain switch
        {
            "light" => on ? "lightbulb" : "lightbulb-outline",
            "switch" => dc == "outlet" ? (on ? "power-plug" : "power-plug-off") : on ? "toggle-switch-variant" : "toggle-switch-variant-off",
            "input_boolean" => on ? "check-circle-outline" : "close-circle-outline",
            "fan" => on ? "fan" : "fan-off",
            "lock" => s.State switch { "unlocked" or "open" => "lock-open-variant", "jammed" => "lock-alert", _ => "lock" },
            "cover" => Cover(dc, s.State is "open" or "opening"),
            "binary_sensor" => BinarySensor(dc, on),
            "sensor" => Sensor(dc, s),
            "person" or "device_tracker" => s.State == "home" ? "account" : "account-arrow-right",
            "climate" => "thermostat",
            "water_heater" => "water-boiler",
            "humidifier" => on ? "air-humidifier" : "air-humidifier-off",
            "media_player" => dc == "tv" ? (s.State == "off" ? "television-off" : "television")
                : s.State is "off" or "standby" ? "speaker-off" : "speaker",
            "alarm_control_panel" => s.State switch
            {
                "armed_home" => "shield-home",
                "armed_away" => "shield-lock",
                "armed_night" => "shield-moon",
                "armed_vacation" => "shield-airplane",
                "disarmed" => "shield-off",
                "triggered" => "bell-ring",
                _ => "shield",
            },
            "scene" => "palette",
            "script" => "script-text",
            "automation" => on ? "robot" : "robot-off",
            "button" or "input_button" => "button-pointer",
            "input_number" or "number" => "ray-vertex",
            "input_select" or "select" => "format-list-bulleted",
            "input_text" or "text" => "form-textbox",
            "input_datetime" => "calendar-clock",
            "calendar" => "calendar",
            "camera" => "video",
            "vacuum" => "robot-vacuum",
            "lawn_mower" => "robot-mower",
            "update" => s.State == "on" ? "package-up" : "package",
            "zone" => "map-marker-radius",
            "timer" => "timer-outline",
            "counter" => "counter",
            "remote" => "remote",
            "siren" => "bullhorn",
            "valve" => s.State is "open" or "opening" ? "valve-open" : "valve-closed",
            "sun" => s.State == "below_horizon" ? "weather-night" : "white-balance-sunny",
            "weather" => Weather(s.State),
            "event" => "eye-check",
            _ => null,
        };
    }

    private static string Cover(string? dc, bool open) => dc switch
    {
        "garage" => open ? "garage-open" : "garage",
        "door" => open ? "door-open" : "door-closed",
        "gate" => open ? "gate-open" : "gate",
        "window" => open ? "window-open" : "window-closed",
        "blind" or "shade" or "curtain" => open ? "blinds-open" : "blinds",
        _ => open ? "window-shutter-open" : "window-shutter",
    };

    private static string BinarySensor(string? dc, bool on) => dc switch
    {
        "door" => on ? "door-open" : "door-closed",
        "garage_door" => on ? "garage-open" : "garage",
        "window" => on ? "window-open" : "window-closed",
        "opening" => on ? "square-outline" : "square",
        "motion" or "occupancy" or "presence" => on ? "motion-sensor" : "motion-sensor-off",
        "moisture" => on ? "water-alert" : "water-off",
        "smoke" => on ? "smoke-detector-alert" : "smoke-detector",
        "gas" or "carbon_monoxide" => on ? "alert" : "check-circle",
        "battery" => on ? "battery-outline" : "battery",
        "connectivity" => on ? "check-network-outline" : "close-network-outline",
        "plug" or "power" => on ? "power-plug" : "power-plug-off",
        "lock" => on ? "lock-open-variant" : "lock",
        "problem" or "safety" => on ? "alert-circle" : "check-circle",
        _ => on ? "checkbox-marked-circle" : "radiobox-blank",
    };

    private static string Sensor(string? dc, EntityState s) => dc switch
    {
        "temperature" => "thermometer",
        "humidity" or "moisture" => "water-percent",
        "power" or "apparent_power" or "reactive_power" => "flash",
        "energy" => "lightning-bolt",
        "battery" => Battery(s.NumericState),
        "illuminance" => "brightness-5",
        "pressure" or "atmospheric_pressure" => "gauge",
        "carbon_dioxide" => "molecule-co2",
        "carbon_monoxide" => "molecule-co",
        "pm25" or "pm10" or "pm1" => "blur",
        "voltage" => "sine-wave",
        "current" => "current-ac",
        "gas" => "meter-gas",
        "water" => "water",
        "timestamp" => "clock",
        "date" => "calendar",
        "duration" => "progress-clock",
        "signal_strength" => "wifi",
        "monetary" => "cash",
        "data_rate" => "transmission-tower",
        "data_size" => "database",
        "distance" => "arrow-left-right",
        "speed" or "wind_speed" => "weather-windy",
        "precipitation" or "precipitation_intensity" => "weather-rainy",
        "volatile_organic_compounds" or "volatile_organic_compounds_parts" => "molecule",
        _ => "eye",
    };

    private static string Battery(double? level) => level switch
    {
        null => "battery-unknown",
        >= 95 => "battery",
        < 5 => "battery-outline",
        var l => $"battery-{(int)Math.Round(l.Value / 10) * 10}",
    };

    /// <summary>HA's icon for a weather condition (sunny, partlycloudy, rainy...).</summary>
    public static string Weather(string state) => state switch
    {
        "sunny" => "weather-sunny",
        "clear-night" => "weather-night",
        "partlycloudy" => "weather-partly-cloudy",
        "rainy" => "weather-rainy",
        "pouring" => "weather-pouring",
        "snowy" => "weather-snowy",
        "snowy-rainy" => "weather-snowy-rainy",
        "fog" => "weather-fog",
        "hail" => "weather-hail",
        "lightning" => "weather-lightning",
        "lightning-rainy" => "weather-lightning-rainy",
        "windy" or "windy-variant" => "weather-windy",
        "exceptional" => "alert-circle-outline",
        _ => "weather-cloudy",
    };
}
