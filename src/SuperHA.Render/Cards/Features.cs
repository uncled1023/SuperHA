using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// HA's card <c>features</c> (the controls under a tile or thermostat), redrawn as e-ink rows with
/// big tap targets: <c>light-brightness</c>, <c>climate-hvac-modes</c> and <c>target-temperature</c>.
/// Unknown feature types are skipped.
/// </summary>
public static class Features
{
    public const float RowHeight = 40, Gap = 8;

    public static List<JsonElement> Supported(JsonElement config, EntityState? state) =>
        config.Arr("features").Where(f => f.Str("type") switch
        {
            "light-brightness" => state?.Domain == "light",
            "climate-hvac-modes" or "target-temperature" => state?.Domain == "climate",
            _ => false,
        }).ToList();

    public static float Height(int count) => count == 0 ? 0 : count * (RowHeight + Gap);

    /// <summary>Draws one feature row in <paramref name="row"/>; <paramref name="inverted"/> is for an active (black) tile.</summary>
    public static void Draw(RenderContext ctx, SKRect row, JsonElement feature, EntityState state, bool inverted)
    {
        switch (feature.Str("type"))
        {
            case "light-brightness": Brightness(ctx, row, state, inverted); break;
            case "climate-hvac-modes": HvacModes(ctx, row, feature, state, inverted); break;
            case "target-temperature": TargetTemperature(ctx, row, state, inverted); break;
        }
    }

    /// <summary>A bar filled to the light's brightness. Tapping a tenth of it sets 10 %…100 %.</summary>
    private static void Brightness(RenderContext ctx, SKRect row, EntityState state, bool inverted)
    {
        var t = ctx.Theme;
        var fg = inverted ? t.Paper : t.Ink;
        var on = state.State == "on";
        var level = on && state.GetNumber("brightness") is { } b ? Math.Clamp(b / 255, 0.01, 1) : on ? 1 : 0;
        var radius = row.Height / 2;
        ctx.Stroke(row, fg, 2, radius);
        if (level > 0)
        {
            var fill = new SKRect(row.Left, row.Top, row.Left + Math.Max(row.Height, (float)(row.Width * level)), row.Bottom);
            ctx.Fill(fill, fg, radius);
        }
        var label = on ? $"{Math.Round(level * 100):0} %" : "Off";
        var labelOnFill = level * row.Width > ctx.Measure(label, 14, Weight.Bold) + 24;
        ctx.TextMiddle(label, row.Left + 14, row.MidY, 14, Weight.Bold, labelOnFill ? (inverted ? t.Ink : t.Paper) : fg);

        for (var i = 0; i < 10; i++)
        {
            var segment = new SKRect(row.Left + row.Width * i / 10, row.Top - 4, row.Left + row.Width * (i + 1) / 10, row.Bottom + 4);
            ctx.AddServiceHit(segment, new ServiceCall("light", "turn_on", state.EntityId, new JsonObject { ["brightness_pct"] = (i + 1) * 10 }));
        }
    }

    /// <summary>One button per HVAC mode, the current one filled.</summary>
    private static void HvacModes(RenderContext ctx, SKRect row, JsonElement feature, EntityState state, bool inverted)
    {
        var t = ctx.Theme;
        var modes = feature.Arr("hvac_modes").Select(m => m.GetString()).OfType<string>().ToList();
        if (modes.Count == 0 && state.Attributes.TryGetValue("hvac_modes", out var all) && all.ValueKind == JsonValueKind.Array)
            modes = all.EnumerateArray().Select(m => m.GetString()).OfType<string>().ToList();
        if (modes.Count == 0) return;

        var fg = inverted ? t.Paper : t.Ink;
        var gap = 6f;
        var width = (row.Width - gap * (modes.Count - 1)) / modes.Count;
        for (var i = 0; i < modes.Count; i++)
        {
            var button = new SKRect(row.Left + i * (width + gap), row.Top, row.Left + i * (width + gap) + width, row.Bottom);
            var selected = state.State == modes[i];
            if (selected) ctx.Fill(button, fg, 10); else ctx.Stroke(button, fg, 2, 10);
            var color = selected ? (inverted ? t.Ink : t.Paper) : fg;
            if (!ctx.Icon("mdi:" + ModeIcon(modes[i]), button.MidX, button.MidY, 22, color))
                ctx.TextMiddle(StateFormatter.Titleize(modes[i]), button.MidX, button.MidY, 13, Weight.Medium, color, SKTextAlign.Center, width - 4);
            if (!selected)
                ctx.AddServiceHit(button, new ServiceCall("climate", "set_hvac_mode", state.EntityId, new JsonObject { ["hvac_mode"] = modes[i] }));
        }
    }

    private static string ModeIcon(string mode) => mode switch
    {
        "off" => "power",
        "heat" => "fire",
        "cool" => "snowflake",
        "heat_cool" => "sun-snowflake-variant",
        "auto" => "thermostat-auto",
        "dry" => "water-percent",
        "fan_only" => "fan",
        _ => "thermostat",
    };

    /// <summary>"−  21°  +" (or two pairs for a low–high range).</summary>
    private static void TargetTemperature(RenderContext ctx, SKRect row, EntityState state, bool inverted)
    {
        var t = ctx.Theme;
        var fg = inverted ? t.Paper : t.Ink;
        if (state.GetNumber("temperature") is { } target)
        {
            StepButtons(ctx, row, state, "temperature", target, fg);
            ctx.TextMiddle(StateFormatter.Number(target) + "°", row.MidX, row.MidY, 18, Weight.Bold, fg, SKTextAlign.Center);
        }
        else if (state.GetNumber("target_temp_low") is { } low && state.GetNumber("target_temp_high") is { } high)
        {
            var half = (row.Width - 36) / 2; // a clear gap between the low and high pairs
            var left = new SKRect(row.Left, row.Top, row.Left + half, row.Bottom);
            var right = new SKRect(row.Right - half, row.Top, row.Right, row.Bottom);
            StepButtons(ctx, left, state, "target_temp_low", low, fg);
            StepButtons(ctx, right, state, "target_temp_high", high, fg);
            ctx.TextMiddle(StateFormatter.Number(low) + "°", left.MidX, row.MidY, 16, Weight.Bold, fg, SKTextAlign.Center);
            ctx.TextMiddle(StateFormatter.Number(high) + "°", right.MidX, row.MidY, 16, Weight.Bold, fg, SKTextAlign.Center);
            ctx.Line(row.MidX, row.Top + 6, row.MidX, row.Bottom - 6, t.Rule, 1.5f);
        }
    }

    /// <summary>Round − and + buttons at either end of <paramref name="row"/>, stepping one target attribute.</summary>
    public static void StepButtons(RenderContext ctx, SKRect row, EntityState state, string attribute, double value, SKColor color)
    {
        var r = Math.Min(row.Height / 2, 20);
        var minus = new SKPoint(row.Left + r, row.MidY);
        var plus = new SKPoint(row.Right - r, row.MidY);
        foreach (var (center, sign) in new[] { (minus, -1), (plus, +1) })
        {
            ctx.Circle(center.X, center.Y, r, color, filled: false, strokeWidth: 2);
            ctx.Line(center.X - r * 0.45f, center.Y, center.X + r * 0.45f, center.Y, color, 2.5f);
            if (sign > 0) ctx.Line(center.X, center.Y - r * 0.45f, center.X, center.Y + r * 0.45f, color, 2.5f);
            var next = Math.Round((value + sign * Step(state)) * 10) / 10;
            ctx.AddServiceHit(SKRect.Create(center.X - r - 8, center.Y - r - 8, r * 2 + 16, r * 2 + 16),
                new ServiceCall("climate", "set_temperature", state.EntityId, SetTemperatureData(state, attribute, next)));
        }
    }

    /// <summary>The step HA would use: the entity's own, else whole degrees for °F-looking ranges and halves otherwise.</summary>
    public static double Step(EntityState state) =>
        state.GetNumber("target_temp_step") ?? (state.GetNumber("max_temp") is > 50 ? 1 : 0.5);

    /// <summary><c>set_temperature</c> needs both ends of a range at once.</summary>
    private static JsonObject SetTemperatureData(EntityState state, string attribute, double value)
    {
        if (attribute == "temperature") return new JsonObject { ["temperature"] = value };
        return new JsonObject
        {
            ["target_temp_low"] = attribute == "target_temp_low" ? value : state.GetNumber("target_temp_low"),
            ["target_temp_high"] = attribute == "target_temp_high" ? value : state.GetNumber("target_temp_high"),
        };
    }

    /// <summary>
    /// A tile's secondary line from <c>state_content</c> ("state", "last_changed", or attribute
    /// names), joined with " · ". Without it, lights that are on add their brightness.
    /// </summary>
    public static string StateContent(JsonElement config, EntityState state, DateTimeOffset now)
    {
        var parts = new List<string>();
        if (config.ValueKind == JsonValueKind.Object && config.TryGetProperty("state_content", out var sc))
        {
            var keys = sc.ValueKind == JsonValueKind.Array ? sc.EnumerateArray().Select(k => k.GetString()) : [sc.GetString()];
            foreach (var key in keys.OfType<string>())
                if (Part(key, state, now) is { Length: > 0 } text) parts.Add(text);
        }
        if (parts.Count == 0)
        {
            parts.Add(StateFormatter.Value(state));
            if (state is { Domain: "light", State: "on" } && Part("brightness", state, now) is { } b) parts.Add(b);
        }
        return string.Join(" · ", parts);
    }

    private static string? Part(string key, EntityState state, DateTimeOffset now) => key switch
    {
        "state" => StateFormatter.Value(state),
        "last_changed" => Ago(state.LastChanged, now),
        "last_updated" => Ago(state.LastUpdated, now),
        "brightness" => state.GetNumber("brightness") is { } b ? $"{Math.Round(b / 2.55):0} %" : null,
        "current_temperature" or "temperature" or "target_temp_low" or "target_temp_high"
            => state.GetNumber(key) is { } d ? StateFormatter.Number(d) + "°" : null,
        _ => state.Attributes.TryGetValue(key, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.Number => StateFormatter.Number(v.GetDouble()),
                JsonValueKind.String => StateFormatter.Titleize(v.GetString() ?? ""),
                JsonValueKind.True => "Yes",
                JsonValueKind.False => "No",
                _ => null,
            }
            : null,
    };

    public static string Ago(DateTimeOffset then, DateTimeOffset now)
    {
        if (then == default) return "";
        var span = now - then;
        return span.TotalMinutes < 1 ? "just now"
            : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min ago"
            : span.TotalDays < 1 ? $"{(int)span.TotalHours} h ago"
            : span.TotalDays < 7 ? $"{(int)span.TotalDays} d ago"
            : then.LocalDateTime.ToString("d MMM", CultureInfo.CurrentCulture);
    }
}
