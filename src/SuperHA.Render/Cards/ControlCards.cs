using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: clock</c>: the time, digital or analog (<c>clock_style</c>), in <c>clock_size</c> small,
/// medium or large. The board redraws once a minute, so seconds are never shown.
/// </summary>
public sealed class ClockCard(JsonElement config) : Card(config)
{
    public override int DefaultGridColumns => 6;

    private string Size => Config.Str("clock_size") ?? "small";
    private bool Analog => Config.Str("clock_style") == "analog";
    private string? Title => Config.Str("title");

    private float DigitalSize => Size switch { "large" => 96, "medium" => 64, _ => 44 };
    private float Diameter => Size switch { "large" => 240, "medium" => 180, _ => 128 };

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 + (Title is null ? 0 : 30) + (Analog ? Math.Min(Diameter, width - 2 * ctx.Theme.Pad) : DigitalSize * 1.15f);

    /// <summary>The time in the card's <c>time_zone</c>, else local.</summary>
    public static DateTime LocalTime(DateTimeOffset now, string? zone)
    {
        if (zone is { Length: > 0 })
        {
            try { return TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime; }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return now.LocalDateTime;
    }

    /// <summary>12- or 24-hour, from <c>time_format</c> or else the culture.</summary>
    public static bool Uses24Hours(string? format) => format switch
    {
        "24" => true,
        "12" => false,
        _ => CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H'),
    };

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var time = LocalTime(ctx.Now, Config.Str("time_zone"));
        var top = rect.Top + t.Pad;
        if (Title is { } title)
        {
            ctx.TextMiddle(title, rect.MidX, top + 12, 16, Weight.Medium, t.Soft, SKTextAlign.Center, rect.Width - 2 * t.Pad);
            top += 30;
        }
        var body = new SKRect(rect.Left + t.Pad, top, rect.Right - t.Pad, rect.Bottom - t.Pad);
        if (Analog) DrawAnalog(ctx, body, time);
        else DrawDigital(ctx, body, time);
    }

    private void DrawDigital(RenderContext ctx, SKRect body, DateTime time)
    {
        var h24 = Uses24Hours(Config.Str("time_format"));
        var text = time.ToString(h24 ? "HH:mm" : "h:mm", CultureInfo.InvariantCulture);
        var size = DigitalSize;
        var suffix = h24 ? "" : time.ToString("tt", CultureInfo.InvariantCulture);
        var suffixSize = size * 0.36f;
        while (size > 20 && ctx.Measure(text, size, Weight.Bold) + (suffix.Length > 0 ? ctx.Measure(suffix, suffixSize, Weight.Medium) + 8 : 0) > body.Width)
        {
            size -= 2;
            suffixSize = size * 0.36f;
        }
        var width = ctx.Measure(text, size, Weight.Bold) + (suffix.Length > 0 ? ctx.Measure(suffix, suffixSize, Weight.Medium) + 8 : 0);
        var x = body.MidX - width / 2;
        ctx.TextMiddle(text, x, body.MidY, size, Weight.Bold);
        if (suffix.Length > 0)
            ctx.TextMiddle(suffix, x + ctx.Measure(text, size, Weight.Bold) + 8, body.MidY + size * 0.18f, suffixSize, Weight.Medium, ctx.Theme.Soft);
    }

    private static void DrawAnalog(RenderContext ctx, SKRect body, DateTime time)
    {
        var t = ctx.Theme;
        var r = Math.Min(body.Width, body.Height) / 2;
        var cx = body.MidX;
        var cy = body.MidY;
        ctx.Circle(cx, cy, r, t.Ink, filled: false, strokeWidth: 3);
        for (var i = 0; i < 12; i++)
        {
            var a = i * MathF.PI / 6;
            var inner = i % 3 == 0 ? r * 0.8f : r * 0.88f;
            ctx.Line(cx + MathF.Sin(a) * inner, cy - MathF.Cos(a) * inner, cx + MathF.Sin(a) * (r - 6), cy - MathF.Cos(a) * (r - 6), t.Ink,
                i % 3 == 0 ? 4 : 2);
        }
        var minutes = time.Minute + time.Second / 60f;
        var hours = time.Hour % 12 + minutes / 60f;
        void Hand(float fraction, float length, float width)
        {
            var a = fraction * MathF.PI * 2;
            ctx.Line(cx, cy, cx + MathF.Sin(a) * length, cy - MathF.Cos(a) * length, t.Ink, width);
        }
        Hand(hours / 12, r * 0.5f, 7);
        Hand(minutes / 60, r * 0.75f, 4);
        ctx.Circle(cx, cy, 6, t.Ink, filled: true);
    }
}

/// <summary>A 270° dial, shared by the light and humidifier cards: track, filled part, and a round marker.</summary>
internal static class Dial
{
    public const float Stroke = 16;

    public static float Diameter(float width, float pad) => Math.Min(width - 2 * pad, 220);

    /// <summary>The dial's oval and centre for a card at <paramref name="rect"/>.</summary>
    public static (SKRect Oval, float Cx, float Cy, float D) Place(RenderContext ctx, SKRect rect)
    {
        var d = Diameter(rect.Width, ctx.Theme.Pad);
        var cx = rect.MidX;
        var cy = rect.Top + ctx.Theme.Pad + d / 2;
        var r = d / 2 - Stroke / 2;
        return (new SKRect(cx - r, cy - r, cx + r, cy + r), cx, cy, d);
    }

    public static float Angle(double fraction) => 135 + 270 * (float)Math.Clamp(fraction, 0, 1);

    /// <summary>A ring on the track at <paramref name="fraction"/> (a current reading).</summary>
    public static void Marker(RenderContext ctx, SKRect oval, double fraction)
    {
        var a = Angle(fraction) * MathF.PI / 180;
        var r = oval.Width / 2;
        var px = oval.MidX + r * MathF.Cos(a);
        var py = oval.MidY + r * MathF.Sin(a);
        ctx.Circle(px, py, Stroke * 0.75f, ctx.Theme.Paper, filled: true);
        ctx.Circle(px, py, Stroke * 0.75f, ctx.Theme.Ink, filled: false, strokeWidth: 3);
    }

    /// <summary>Round − and + buttons at the ends of <paramref name="row"/>, each calling its own service.</summary>
    public static void Steppers(RenderContext ctx, SKRect row, ServiceCall? minus, ServiceCall? plus)
    {
        var r = Math.Min(row.Height / 2, 20);
        foreach (var (cx, call, sign) in new[] { (row.Left + r, minus, -1), (row.Right - r, plus, 1) })
        {
            var color = call is null ? ctx.Theme.Rule : ctx.Theme.Ink;
            ctx.Circle(cx, row.MidY, r, color, filled: false, strokeWidth: 2);
            ctx.Line(cx - r * 0.45f, row.MidY, cx + r * 0.45f, row.MidY, color, 2.5f);
            if (sign > 0) ctx.Line(cx, row.MidY - r * 0.45f, cx, row.MidY + r * 0.45f, color, 2.5f);
            if (call is not null) ctx.AddServiceHit(SKRect.Create(cx - r - 8, row.MidY - r - 8, r * 2 + 16, r * 2 + 16), call);
        }
    }
}

/// <summary>
/// <c>type: light</c>: a dial filled to the light's brightness with its icon in the middle (tap to
/// toggle), and −/+ beside the name to step the brightness by 10 %.
/// </summary>
public sealed class LightCard(JsonElement config) : Card(config)
{
    public override int DefaultGridColumns => 6;

    private const float StepRow = 44, NameRow = 30;

    /// <summary>The dial's open bottom is cut off: the −/+ row sits just under the arc's ends.</summary>
    private static float DialHeight(float width, float pad) => Dial.Diameter(width, pad) * 0.86f + 8;

    public override float Measure(RenderContext ctx, float width) => ctx.Theme.Pad * 2 + DialHeight(width, ctx.Theme.Pad) + StepRow + NameRow;

    private static bool Dimmable(EntityState s) =>
        s.GetNumber("brightness") is not null
        || (s.Attributes.TryGetValue("supported_color_modes", out var modes) && modes.ValueKind == JsonValueKind.Array
            && modes.EnumerateArray().Any(m => m.GetString() is not ("onoff" or null)));

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var (oval, cx, cy, d) = Dial.Place(ctx, rect);
        ctx.Arc(oval, 135, 270, t.Wash, Dial.Stroke);

        // Under the dial: − and + at either end, then the name across the full width.
        var stepTop = rect.Top + t.Pad + DialHeight(rect.Width, t.Pad);
        var stepRow = new SKRect(rect.Left + t.Pad, stepTop, rect.Right - t.Pad, stepTop + StepRow);
        var name = nameOverride ?? state?.FriendlyName ?? entityId ?? "";
        ctx.TextMiddle(name, cx, stepRow.Bottom + NameRow / 2, ctx.Fit(name, 16, 13, Weight.Medium, rect.Width - 2 * t.Pad), Weight.Medium,
            align: SKTextAlign.Center, maxWidth: rect.Width - 2 * t.Pad);
        if (state is null || !state.IsAvailable)
        {
            ctx.TextMiddle(state is null ? "not found" : "Unavailable", cx, cy, 18, Weight.Medium, t.Soft, SKTextAlign.Center);
            return;
        }

        var on = state.State == "on";
        var dimmable = Dimmable(state);
        var level = on ? state.GetNumber("brightness") is { } b ? Math.Clamp(b / 255, 0.01, 1) : 1 : 0;
        if (level > 0) ctx.Arc(oval, 135, Dial.Angle(level) - 135, t.Ink, Dial.Stroke);

        // The icon in a disc (black when on, as tiles show it) over the level. Tapping it toggles the light.
        var discR = d * 0.2f;
        var discY = cy - d * 0.07f;
        ctx.Circle(cx, discY, discR, on ? t.Ink : t.Wash, filled: true);
        if (!ctx.Icon(EntityIcons.For(state, Config.Str("icon")), cx, discY, discR * 1.15f, on ? t.Paper : t.Ink))
            ctx.Circle(cx, discY, discR * 0.4f, on ? t.Paper : t.Ink, filled: true);
        ctx.AddHit(new SKRect(cx - d * 0.32f, cy - d * 0.32f, cx + d * 0.32f, cy + d * 0.32f), state.EntityId, TapAction.Toggle);

        var label = !on ? "Off" : dimmable ? $"{Math.Round(level * 100):0} %" : "On";
        ctx.TextMiddle(label, cx, cy + d * 0.26f, Math.Clamp(d * 0.15f, 16, 26), Weight.Bold, align: SKTextAlign.Center);
        if (dimmable)
        {
            var pct = (int)Math.Round(level * 100);
            ServiceCall Set(int value) => value <= 0
                ? new ServiceCall("light", "turn_off", state.EntityId)
                : new ServiceCall("light", "turn_on", state.EntityId, new JsonObject { ["brightness_pct"] = Math.Min(100, value) });
            Dial.Steppers(ctx, stepRow, on ? Set((pct - 1) / 10 * 10) : null, pct >= 100 ? null : Set((pct / 10 + 1) * 10));
        }
    }
}

/// <summary>
/// <c>type: humidifier</c>: like the thermostat. The target humidity is the filled arc, the current
/// humidity a ring, −/+ step the target and the corner button turns it on or off.
/// </summary>
public sealed class HumidifierCard(JsonElement config) : Card(config)
{
    public override float Measure(RenderContext ctx, float width) => ctx.Theme.Pad * 2 + Dial.Diameter(width, ctx.Theme.Pad) + 52;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var (oval, cx, cy, d) = Dial.Place(ctx, rect);
        ctx.Arc(oval, 135, 270, t.Wash, Dial.Stroke);

        var nameRow = new SKRect(rect.Left + t.Pad, rect.Bottom - t.Pad - 44, rect.Right - t.Pad, rect.Bottom - t.Pad);
        ctx.TextMiddle(nameOverride ?? state?.FriendlyName ?? entityId ?? "", cx, nameRow.MidY, 17, Weight.Medium, align: SKTextAlign.Center,
            maxWidth: nameRow.Width - 100);
        if (state is null || !state.IsAvailable)
        {
            ctx.TextMiddle(state is null ? "not found" : "Unavailable", cx, cy, 20, Weight.Medium, t.Soft, SKTextAlign.Center);
            return;
        }

        var min = state.GetNumber("min_humidity") ?? 0;
        var max = state.GetNumber("max_humidity") ?? 100;
        double Fraction(double v) => max > min ? (v - min) / (max - min) : 0;
        var on = state.State == "on";
        var target = state.GetNumber("humidity");
        var current = state.GetNumber("current_humidity");
        if (on && target is { } tg) ctx.Arc(oval, 135, Dial.Angle(Fraction(tg)) - 135, t.Ink, Dial.Stroke);
        if (current is { } c) Dial.Marker(ctx, oval, Fraction(c));

        var action = state.GetString("action") is { } a ? StateFormatter.Titleize(a) : StateFormatter.Value(state);
        // The mode only if it fits; the action matters more.
        if (state.GetString("mode") is { } mode && on && ctx.Measure($"{action} · {StateFormatter.Titleize(mode)}", 16, Weight.Medium) <= d * 0.7f)
            action += " · " + StateFormatter.Titleize(mode);
        ctx.TextMiddle(action, cx, cy - d * 0.2f, 16, Weight.Medium, t.Soft, SKTextAlign.Center, d * 0.7f);
        ctx.TextMiddle(!on ? "Off" : target is { } tt ? $"{StateFormatter.Number(tt)} %" : "On", cx, cy + 4, Math.Min(56, d * 0.22f), Weight.Bold,
            align: SKTextAlign.Center);
        if (current is { } cur)
            ctx.TextMiddle($"Now {StateFormatter.Number(cur)} %", cx, cy + d * 0.2f, 15, Weight.Regular, t.Soft, SKTextAlign.Center);

        // Power, top right.
        var power = new SKPoint(rect.Right - t.Pad - 18, rect.Top + t.Pad + 18);
        if (on) ctx.Circle(power.X, power.Y, 18, t.Ink, filled: true);
        else ctx.Circle(power.X, power.Y, 18, t.Ink, filled: false, strokeWidth: 2);
        ctx.Icon("mdi:power", power.X, power.Y, 22, on ? t.Paper : t.Ink);
        ctx.AddHit(SKRect.Create(power.X - 26, power.Y - 26, 52, 52), state.EntityId, TapAction.Toggle);

        if (on && target is { } value)
        {
            ServiceCall? Set(double v) => v < min || v > max ? null
                : new ServiceCall("humidifier", "set_humidity", state.EntityId, new JsonObject { ["humidity"] = v });
            Dial.Steppers(ctx, nameRow, Set(value - 1), Set(value + 1));
        }
    }
}

/// <summary>
/// <c>type: media-control</c>: artwork (in grey), title and artist, how far through it is, and
/// previous / play-pause / next / power buttons for what the player supports.
/// </summary>
public sealed class MediaControlCard(JsonElement config) : Card(config)
{
    private const float Art = 104, ControlRow = 52, ProgressRow = 30;
    private const int Pause = 1, Previous = 16, Next = 32, TurnOn = 128, TurnOff = 256, Play = 16384;

    private static bool IsOff(EntityState? s) => s is null || !s.IsAvailable || s.State is "off" or "standby";

    public override IEnumerable<DataNeed> NeedsFor(Func<string, EntityState?> state) =>
        Config.Str("entity") is { } id && state(id) is { } s && !IsOff(s) && Picture(s) is { } url ? [new ImageNeed(url)] : [];

    private static string? Picture(EntityState s) => s.GetString("entity_picture_local") ?? s.GetString("entity_picture");

    public override float Measure(RenderContext ctx, float width)
    {
        var state = ctx.State(Config.Str("entity"));
        if (IsOff(state)) return ctx.Theme.Pad * 2 + 48;
        return ctx.Theme.Pad * 2 + Art + (state!.GetNumber("media_duration") is > 0 ? ProgressRow : 8) + ControlRow;
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var name = nameOverride ?? state?.FriendlyName ?? entityId ?? "";
        var features = (int)(state?.GetNumber("supported_features") ?? 0);

        if (IsOff(state))
        {
            var cy = rect.Top + t.Pad + 24;
            ctx.Icon(EntityIcons.For(state, Config.Str("icon")) ?? "mdi:cast", left + 14, cy, 26, t.Soft);
            ctx.TextMiddle(name, left + 36, cy - 9, 17, Weight.Medium, maxWidth: right - left - 100);
            ctx.TextMiddle(state is null ? "not found" : StateFormatter.Value(state), left + 36, cy + 11, 14, Weight.Regular, t.Soft);
            if (state is { IsAvailable: true } && (features & TurnOn) != 0)
                PowerButton(ctx, new SKPoint(right - 20, cy), state, on: false);
            return;
        }

        // Artwork (or a big icon), then the text beside it.
        var art = SKRect.Create(left, rect.Top + t.Pad, Art, Art);
        var still = Picture(state!) is { } url ? ctx.Data.Image(url) : null;
        if (still?.Image is { } image)
        {
            ctx.Canvas.Save();
            using (var clip = new SKRoundRect(art, 8)) ctx.Canvas.ClipRoundRect(clip, antialias: true);
            var scale = Math.Max(art.Width / image.Width, art.Height / image.Height);
            var w = image.Width * scale;
            var h = image.Height * scale;
            ctx.Canvas.DrawImage(image, SKRect.Create(art.MidX - w / 2, art.MidY - h / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            ctx.Canvas.Restore();
            ctx.Stroke(art, t.Ink, 1.5f, 8);
        }
        else
        {
            ctx.Fill(art, t.Wash, 8);
            ctx.Icon(EntityIcons.For(state, Config.Str("icon")) ?? "mdi:music", art.MidX, art.MidY, 48, t.Ink);
        }

        var textLeft = art.Right + 14;
        var textWidth = right - textLeft;
        var y = art.Top;
        ctx.TextMiddle(state!.GetString("app_name") is { } app ? $"{name} · {app}" : name, textLeft, y + 9, 13, Weight.Medium, t.Soft, maxWidth: textWidth);
        y += 22;
        var title = state.GetString("media_title") ?? StateFormatter.Value(state);
        foreach (var line in ctx.Wrap(title, 18, Weight.Bold, textWidth).Take(2))
        {
            ctx.TextMiddle(line, textLeft, y + 11, 18, Weight.Bold, maxWidth: textWidth);
            y += 23;
        }
        var artist = state.GetString("media_artist") ?? state.GetString("media_album_name") ?? state.GetString("media_series_title");
        if (artist is not null) ctx.TextMiddle(artist, textLeft, y + 10, 15, Weight.Regular, t.Soft, maxWidth: textWidth);
        var status = state.State == "playing" ? "" : StateFormatter.Value(state);
        if (status.Length > 0) ctx.TextMiddle(status, textLeft, art.Bottom - 8, 13, Weight.Medium, t.Soft);

        y = art.Bottom;
        if (state.GetNumber("media_duration") is > 0 and var duration)
        {
            var position = Position(state, ctx.Now);
            var bar = new SKRect(left, y + 12, right, y + 18);
            ctx.Fill(bar, t.Wash, 3);
            var fraction = (float)Math.Clamp(position / duration, 0, 1);
            if (fraction > 0) ctx.Fill(new SKRect(bar.Left, bar.Top, bar.Left + Math.Max(6, bar.Width * fraction), bar.Bottom), t.Ink, 3);
            ctx.TextMiddle(Clock(position), left, bar.Bottom + 8, 11, Weight.Regular, t.Soft);
            ctx.TextMiddle(Clock(duration), right, bar.Bottom + 8, 11, Weight.Regular, t.Soft, SKTextAlign.Right);
            y += ProgressRow;
        }
        else y += 8;

        // Controls, centred: previous, play/pause, next; power at the right.
        var cyRow = y + ControlRow / 2;
        var playing = state.State == "playing";
        var buttons = new List<(string Icon, string Service, bool Big)>();
        if ((features & Previous) != 0) buttons.Add(("mdi:skip-previous", "media_previous_track", false));
        if ((features & (Pause | Play)) != 0) buttons.Add((playing ? "mdi:pause" : "mdi:play", "media_play_pause", true));
        if ((features & Next) != 0) buttons.Add(("mdi:skip-next", "media_next_track", false));
        var spacing = 64f;
        var x = rect.MidX - (buttons.Count - 1) * spacing / 2;
        foreach (var (icon, service, big) in buttons)
        {
            if (big)
            {
                ctx.Circle(x, cyRow, 22, t.Ink, filled: true);
                ctx.Icon(icon, x, cyRow, 28, t.Paper);
            }
            else ctx.Icon(icon, x, cyRow, 30, t.Ink);
            ctx.AddServiceHit(SKRect.Create(x - 28, cyRow - 26, 56, 52), new ServiceCall("media_player", service, state.EntityId));
            x += spacing;
        }
        if ((features & TurnOff) != 0) PowerButton(ctx, new SKPoint(right - 20, cyRow), state, on: true);
    }

    private static void PowerButton(RenderContext ctx, SKPoint c, EntityState state, bool on)
    {
        ctx.Circle(c.X, c.Y, 18, ctx.Theme.Ink, filled: false, strokeWidth: 2);
        ctx.Icon("mdi:power", c.X, c.Y, 22, ctx.Theme.Ink);
        ctx.AddServiceHit(SKRect.Create(c.X - 26, c.Y - 26, 52, 52), new ServiceCall("media_player", on ? "turn_off" : "turn_on", state.EntityId));
    }

    /// <summary>Seconds in: the reported position, plus the time since it was reported while playing.</summary>
    public static double Position(EntityState s, DateTimeOffset now)
    {
        var position = s.GetNumber("media_position") ?? 0;
        if (s.State == "playing" && s.GetString("media_position_updated_at") is { } at
            && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out var updated) && now > updated)
            position += (now - updated).TotalSeconds;
        return Math.Min(position, s.GetNumber("media_duration") ?? position);
    }

    private static string Clock(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : span.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// <c>type: plant-status</c>: a plant entity's readings. A reading HA flags as a problem is drawn
/// inverted (black with white text) and named in the header, instead of in red.
/// </summary>
public sealed class PlantStatusCard(JsonElement config) : Card(config)
{
    private static readonly (string Attribute, string Icon)[] Readings =
    [
        ("temperature", "mdi:thermometer"), ("moisture", "mdi:water"), ("brightness", "mdi:white-balance-sunny"),
        ("conductivity", "mdi:emoticon-poop"), ("battery", "mdi:battery"),
    ];

    public override float Measure(RenderContext ctx, float width) => ctx.Theme.Pad * 2 + 54 + 76;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var top = rect.Top + t.Pad;
        var problem = state?.GetString("problem") is { } p && p != "none" ? p : null;

        ctx.Icon(EntityIcons.For(state, Config.Str("icon")) ?? "mdi:flower", left + 14, top + 18, 28, t.Ink);
        ctx.TextMiddle(nameOverride ?? state?.FriendlyName ?? entityId ?? "", left + 38, top + (problem is null ? 18 : 9), 20, Weight.Bold,
            maxWidth: right - left - 38);
        if (state is null) ctx.TextMiddle("not found", left + 38, top + 32, 14, Weight.Regular, t.Soft);
        else if (problem is not null) ctx.TextMiddle("Needs attention: " + problem, left + 38, top + 31, 14, Weight.Medium, maxWidth: right - left - 38);
        if (state is null) return;

        var shown = Readings.Where(r => state.Attributes.ContainsKey(r.Attribute)).ToList();
        if (shown.Count == 0) return;
        var cellTop = top + 54;
        var cellWidth = (right - left) / shown.Count;
        for (var i = 0; i < shown.Count; i++)
        {
            var (attribute, icon) = shown[i];
            var cell = new SKRect(left + i * cellWidth + 3, cellTop, left + (i + 1) * cellWidth - 3, cellTop + 70);
            var flagged = problem?.Contains(attribute, StringComparison.OrdinalIgnoreCase) == true;
            if (flagged) ctx.Fill(cell, t.Ink, 10);
            var fg = flagged ? t.Paper : t.Ink;
            ctx.Icon(icon, cell.MidX, cell.Top + 18, 24, fg);
            var value = state.GetNumber(attribute) is { } v ? StateFormatter.Number(v) : "—";
            ctx.TextMiddle(value, cell.MidX, cell.Top + 43, 16, Weight.Bold, fg, SKTextAlign.Center, cell.Width - 4);
            var unit = Unit(state, attribute);
            if (unit is not null) ctx.TextMiddle(unit, cell.MidX, cell.Top + 60, 11, Weight.Regular, flagged ? t.Paper : t.Soft, SKTextAlign.Center, cell.Width - 4);
        }
    }

    private static string? Unit(EntityState s, string attribute) =>
        s.Attributes.TryGetValue("unit_of_measurement_dict", out var units) && units.ValueKind == JsonValueKind.Object
        && units.TryGetProperty(attribute, out var u) && u.ValueKind == JsonValueKind.String
            ? u.GetString()
            : attribute switch { "moisture" or "battery" => "%", "brightness" => "lx", "conductivity" => "µS/cm", _ => null };
}

/// <summary>
/// <c>type: alarm-panel</c>: the alarm's state, and buttons to arm (the card's <c>states</c>) or
/// disarm. There is no keypad on the board: an action that needs a code is shown but not tappable.
/// </summary>
public sealed class AlarmPanelCard(JsonElement config) : Card(config)
{
    private const float HeaderHeight = 52, ButtonHeight = 48;

    private List<string> States
    {
        get
        {
            var states = Config.Arr("states").Select(s => s.GetString()).OfType<string>().ToList();
            return states.Count > 0 ? states : ["arm_home", "arm_away"];
        }
    }

    private static bool CodeNeeded(EntityState s, bool arming) =>
        s.GetString("code_format") is not null && (!arming || s.Attributes.GetValueOrDefault("code_arm_required").ValueKind != JsonValueKind.False);

    public override float Measure(RenderContext ctx, float width)
    {
        var state = ctx.State(Config.Str("entity"));
        var note = state is not null && Actions(state).Any(a => a.NeedsCode);
        return ctx.Theme.Pad * 2 + HeaderHeight + 12 + ButtonHeight + (note ? 28 : 0);
    }

    private List<(string Label, string Service, bool NeedsCode)> Actions(EntityState s)
    {
        if (!s.IsAvailable) return [];
        if (s.State is "disarmed")
            return States.Select(a => (Label(a), "alarm_" + a, CodeNeeded(s, arming: true))).ToList();
        return [("Disarm", "alarm_disarm", CodeNeeded(s, arming: false))];
    }

    private static string Label(string action) => action switch
    {
        "arm_home" => "Arm home",
        "arm_away" => "Arm away",
        "arm_night" => "Arm night",
        "arm_vacation" => "Arm vacation",
        "arm_custom_bypass" => "Custom bypass",
        _ => StateFormatter.Titleize(action),
    };

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var (entityId, nameOverride) = EntityConfig;
        var state = ctx.State(entityId);
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var top = rect.Top + t.Pad;

        // Header: icon in a disc (black unless disarmed), name, state.
        var armed = state is { IsAvailable: true } && state.State != "disarmed";
        var disc = new SKPoint(left + 24, top + HeaderHeight / 2);
        ctx.Circle(disc.X, disc.Y, 24, armed ? t.Ink : t.Wash, filled: true);
        ctx.Icon(EntityIcons.For(state, Config.Str("icon")) ?? "mdi:shield", disc.X, disc.Y, 28, armed ? t.Paper : t.Ink);
        ctx.TextMiddle(nameOverride ?? state?.FriendlyName ?? entityId ?? "", left + 60, disc.Y - 11, 15, Weight.Medium, t.Soft, maxWidth: right - left - 60);
        ctx.TextMiddle(state is null ? "not found" : StateText(state), left + 60, disc.Y + 11, 22, Weight.Bold, maxWidth: right - left - 60);
        if (state is null) return;

        var actions = Actions(state);
        if (actions.Count == 0) return;
        var y = top + HeaderHeight + 12;
        var gap = 8f;
        var width = (right - left - gap * (actions.Count - 1)) / actions.Count;
        for (var i = 0; i < actions.Count; i++)
        {
            var (label, service, needsCode) = actions[i];
            var button = new SKRect(left + i * (width + gap), y, left + i * (width + gap) + width, y + ButtonHeight);
            ctx.Stroke(button, needsCode ? t.Rule : t.Ink, 2, 10);
            ctx.TextMiddle(label, button.MidX, button.MidY, 15, Weight.Bold, needsCode ? t.Rule : t.Ink, SKTextAlign.Center, button.Width - 8);
            if (!needsCode) ctx.AddServiceHit(button, new ServiceCall("alarm_control_panel", service, state.EntityId));
        }
        if (actions.Any(a => a.NeedsCode))
            ctx.TextMiddle("Needs the alarm code: use HA", left, y + ButtonHeight + 16, 13, Weight.Regular, t.Soft);
    }

    private static string StateText(EntityState s) => s.State switch
    {
        "armed_home" => "Armed home",
        "armed_away" => "Armed away",
        "armed_night" => "Armed night",
        "armed_vacation" => "Armed vacation",
        "armed_custom_bypass" => "Armed (custom)",
        _ => StateFormatter.Value(s),
    };
}
