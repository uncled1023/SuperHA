using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Cards;

/// <summary><c>type: gauge</c>: a half-circle dial. Severity colours become nothing; the value carries it.</summary>
public sealed class GaugeCard(JsonElement config) : Card(config)
{
    private const float Stroke = 18;

    public override int DefaultGridColumns => 6;

    private static float Radius(float width, float pad) => Math.Min((width - 2 * pad) / 2 - Stroke / 2, 84);

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad + Stroke / 2 + Radius(width, ctx.Theme.Pad) + 56 + ctx.Theme.Pad;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);

        var r = Radius(rect.Width, t.Pad);
        var cx = rect.MidX;
        var cy = rect.Top + t.Pad + Stroke / 2 + r;
        var oval = new SKRect(cx - r, cy - r, cx + r, cy + r);
        ctx.Arc(oval, 180, 180, t.Wash, Stroke, roundCaps: false);

        var min = Config.Num("min") ?? 0;
        var max = Config.Num("max") ?? 100;
        var value = state is null ? null : Config.Str("attribute") is { } a ? state.GetNumber(a) : state.NumericState;
        if (value is { } v && max > min)
        {
            var f = (float)Math.Clamp((v - min) / (max - min), 0, 1);
            ctx.Arc(oval, 180, 180 * f, t.Ink, Stroke, roundCaps: false);
        }

        var text = value is { } val ? StateFormatter.Number(val) : "—";
        var unit = Config.Str("unit") ?? state?.Unit;
        ctx.Text(text, cx, cy - 4, Math.Min(40, r * 0.55f), Weight.Bold, align: SKTextAlign.Center);
        if (unit is not null) ctx.TextMiddle(unit, cx, cy + 16, 15, Weight.Medium, t.Soft, SKTextAlign.Center);
        ctx.TextMiddle(nameOverride ?? state?.FriendlyName ?? entityId ?? "", cx, cy + 44, 16, Weight.Medium,
            align: SKTextAlign.Center, maxWidth: rect.Width - 2 * t.Pad);
    }
}

/// <summary>
/// <c>type: thermostat</c>: a 270° dial. HA says "heating" with orange; here it's said in words,
/// the target is the filled arc and the current temperature a ring on the track.
/// </summary>
public sealed class ThermostatCard(JsonElement config) : Card(config)
{
    private const float Stroke = 16;

    private static float Diameter(float width, float pad) => Math.Min(width - 2 * pad, 230);

    private static float DialHeight(float width, float pad) => pad + Diameter(width, pad) * 0.86f + 36;

    /// <summary>A low–high range gets its own −/+ row; a single target has its buttons beside the name.</summary>
    private static bool HasRangeRow(EntityState? s) =>
        s is { IsAvailable: true } && s.State != "off" && s.GetNumber("temperature") is null
        && s.GetNumber("target_temp_low") is not null && s.GetNumber("target_temp_high") is not null;

    public override float Measure(RenderContext ctx, float width)
    {
        var state = ctx.State(Config.Str("entity"));
        var rows = Features.Supported(Config, state).Count + (HasRangeRow(state) ? 1 : 0);
        return DialHeight(width, ctx.Theme.Pad) + Features.Height(rows) + ctx.Theme.Pad - (rows > 0 ? Features.Gap : 0);
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);

        var d = Diameter(rect.Width, t.Pad);
        var cx = rect.MidX;
        var cy = rect.Top + t.Pad + d / 2;
        var r = d / 2 - Stroke / 2;
        var oval = new SKRect(cx - r, cy - r, cx + r, cy + r);
        ctx.Arc(oval, 135, 270, t.Wash, Stroke);

        var name = nameOverride ?? state?.FriendlyName ?? entityId ?? "";
        var nameY = rect.Top + DialHeight(rect.Width, t.Pad) - 18;
        ctx.TextMiddle(name, cx, nameY, 17, Weight.Medium, align: SKTextAlign.Center, maxWidth: rect.Width - 2 * t.Pad - 100);
        if (state is null || !state.IsAvailable)
        {
            ctx.TextMiddle(state is null ? "not found" : "Unavailable", cx, cy, 22, Weight.Medium, t.Soft, SKTextAlign.Center);
            return;
        }

        var min = state.GetNumber("min_temp") ?? 7;
        var max = state.GetNumber("max_temp") ?? 35;
        float Angle(double temp) => 135 + 270 * (float)Math.Clamp((temp - min) / (max - min), 0, 1);

        var target = state.GetNumber("temperature");
        var low = state.GetNumber("target_temp_low");
        var high = state.GetNumber("target_temp_high");
        var off = state.State == "off";
        string targetText;
        if (off) targetText = "Off";
        else if (target is { } tt)
        {
            ctx.Arc(oval, 135, Angle(tt) - 135, t.Ink, Stroke);
            targetText = StateFormatter.Number(tt) + "°";
        }
        else if (low is { } lo && high is { } hi)
        {
            ctx.Arc(oval, Angle(lo), Angle(hi) - Angle(lo), t.Ink, Stroke);
            targetText = $"{StateFormatter.Number(lo)}–{StateFormatter.Number(hi)}°";
        }
        else targetText = StateFormatter.Value(state);

        var current = state.GetNumber("current_temperature");
        if (current is { } c)
        {
            var a = Angle(c) * MathF.PI / 180;
            var px = cx + r * MathF.Cos(a);
            var py = cy + r * MathF.Sin(a);
            ctx.Circle(px, py, Stroke * 0.75f, t.Paper, filled: true);
            ctx.Circle(px, py, Stroke * 0.75f, t.Ink, filled: false, strokeWidth: 3);
        }

        var action = state.GetString("hvac_action") is { } act ? StateFormatter.Titleize(act) : StateFormatter.Value(state);
        ctx.TextMiddle(action, cx, cy - d * 0.2f, 17, Weight.Medium, t.Soft, SKTextAlign.Center);
        // Shrink rather than truncate: "68–72°" must stay readable inside the dial.
        var size = Math.Min(64, d * 0.22f);
        while (size > 18 && ctx.Measure(targetText, size, Weight.Bold) > d * 0.62f) size -= 2;
        ctx.TextMiddle(targetText, cx, cy + 4, size, Weight.Bold, align: SKTextAlign.Center, maxWidth: d * 0.7f);
        if (current is { } cur)
            ctx.TextMiddle($"Now {StateFormatter.Number(cur)}°", cx, cy + d * 0.2f, 16, Weight.Regular, t.Soft, SKTextAlign.Center);

        // −/+ for the target: beside the name for a single target, a row of two pairs for a range.
        if (!off && target is { } single)
            Features.StepButtons(ctx, new SKRect(rect.Left + t.Pad, nameY - 20, rect.Right - t.Pad, nameY + 20), state, "temperature", single, t.Ink);
        var y = rect.Top + DialHeight(rect.Width, t.Pad);
        if (HasRangeRow(state))
        {
            Features.Draw(ctx, new SKRect(rect.Left + t.Pad, y, rect.Right - t.Pad, y + Features.RowHeight),
                JsonDocument.Parse("""{"type":"target-temperature"}""").RootElement, state, inverted: false);
            y += Features.RowHeight + Features.Gap;
        }
        foreach (var feature in Features.Supported(Config, state))
        {
            Features.Draw(ctx, new SKRect(rect.Left + t.Pad, y, rect.Right - t.Pad, y + Features.RowHeight), feature, state, inverted: false);
            y += Features.RowHeight + Features.Gap;
        }
    }
}
