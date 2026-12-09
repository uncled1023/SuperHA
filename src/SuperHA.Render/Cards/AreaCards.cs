using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: area</c>: the area's icon and name, its temperature and humidity, alert marks (motion,
/// moisture... that are on), and one button per kind of switchable device (lights, fans, switches)
/// that turns them all off, or all on when none are.
/// </summary>
public sealed class AreaCard(JsonElement config) : Card(config)
{
    private const float HeadHeight = 64, ControlHeight = 44;

    public override IEnumerable<DataNeed> Needs => [AreaNeed.Instance];

    public override IEnumerable<string> ExtraEntities(RenderData data) =>
        data.Areas is { } registry && registry.Find(Config.Str("area")) is { } area ? registry.EntitiesIn(area.Id) : [];

    private List<string> Strings(string name, params string[] fallback)
    {
        var values = Config.Arr(name).Select(v => v.GetString()).OfType<string>().ToList();
        return Config.ValueKind == JsonValueKind.Object && Config.TryGetProperty(name, out _) ? values : fallback.ToList();
    }

    /// <summary>The domains with a group button: the <c>area-controls</c> feature's <c>controls</c>, else HA's classic three.</summary>
    private List<string> ControlDomains
    {
        get
        {
            var feature = Config.Arr("features").FirstOrDefault(f => f.Str("type") == "area-controls");
            if (feature.ValueKind == JsonValueKind.Object)
            {
                var controls = feature.Arr("controls").Select(c => c.GetString()).OfType<string>().ToList();
                return controls.Count > 0 ? controls : ["light", "fan", "switch"];
            }
            return ["light", "fan", "switch"];
        }
    }

    private (Area? Area, List<EntityState> Entities)? Resolve(RenderContext ctx)
    {
        if (ctx.Data.Areas is not { } registry) return null;
        var area = registry.Find(Config.Str("area"));
        if (area is null) return (null, []);
        return (area, registry.EntitiesIn(area.Id).Select(ctx.State).OfType<EntityState>().ToList());
    }

    private List<(string Domain, List<EntityState> Entities)> Controls(List<EntityState> entities) =>
        ControlDomains.Select(d => (d, entities.Where(e => ControlDomain(e) == d && e.IsAvailable).ToList()))
            .Where(c => c.Item2.Count > 0).ToList();

    /// <summary>"light", "fan", "switch"; HA's area controls also split out cover kinds, not drawn here.</summary>
    private static string ControlDomain(EntityState e) => e.Domain;

    public override float Measure(RenderContext ctx, float width)
    {
        var resolved = Resolve(ctx);
        var controls = resolved is { } r ? Controls(r.Entities).Count : 0;
        return HeadHeight + (controls > 0 ? ControlHeight + 12 : 0);
    }

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var left = rect.Left + 12;
        var right = rect.Right - 12;
        var cy = rect.Top + HeadHeight / 2;
        var resolved = Resolve(ctx);

        ctx.Circle(left + 18, cy, 18, t.Wash, filled: true);
        var icon = Config.Str("icon") ?? resolved?.Area?.Icon ?? "mdi:texture-box";
        ctx.Icon(icon, left + 18, cy, 22, t.Ink);
        var textLeft = left + 46;

        if (resolved is not { } r)
        {
            ctx.TextMiddle(Config.Str("name") ?? Config.Str("area") ?? "Area", textLeft, cy - 10, 16, Weight.Medium, maxWidth: right - textLeft);
            ctx.TextMiddle("Loading…", textLeft, cy + 11, 14, Weight.Regular, t.Soft);
            return;
        }
        if (r.Area is not { } area)
        {
            ctx.TextMiddle(Config.Str("name") ?? Config.Str("area") ?? "Area", textLeft, cy - 10, 16, Weight.Medium, maxWidth: right - textLeft);
            ctx.TextMiddle("Area not found", textLeft, cy + 11, 14, Weight.Regular, t.Soft);
            return;
        }

        // Alerts: on binary sensors of the alert classes, as black discs at the right.
        var alertClasses = Strings("alert_classes", "moisture", "motion");
        var alerts = r.Entities.Where(e => e.Domain == "binary_sensor" && e.State == "on" && e.GetString("device_class") is { } dc && alertClasses.Contains(dc))
            .GroupBy(e => e.GetString("device_class")!).Select(g => g.First()).ToList();
        var x = right - 16;
        foreach (var alert in alerts)
        {
            ctx.Circle(x, cy, 16, t.Ink, filled: true);
            ctx.Icon(EntityIcons.For(alert), x, cy, 20, t.Paper);
            x -= 38;
        }
        var textRight = x + 16 - 8;

        var sensors = SensorLine(ctx, area, r.Entities, Strings("sensor_classes", "temperature", "humidity"));
        var alertText = string.Join(", ", alerts.Select(a => AlertWord(a.GetString("device_class")!)));
        var line = string.Join(" · ", new[] { sensors, alertText }.Where(s => s.Length > 0));
        // No sensors or alerts: the name sits in the middle rather than above an empty line.
        ctx.TextMiddle(Config.Str("name") ?? area.Name, textLeft, line.Length > 0 ? cy - 10 : cy, 16, Weight.Medium, maxWidth: textRight - textLeft);
        if (line.Length > 0) ctx.TextMiddle(line, textLeft, cy + 11, 14, Weight.Regular, t.Soft, maxWidth: textRight - textLeft);

        var controls = Controls(r.Entities);
        if (controls.Count == 0) return;
        var row = new SKRect(rect.Left + 12, rect.Top + HeadHeight, rect.Right - 12, rect.Top + HeadHeight + ControlHeight);
        var gap = 8f;
        var width = (row.Width - gap * (controls.Count - 1)) / controls.Count;
        for (var i = 0; i < controls.Count; i++)
        {
            var (domain, entities) = controls[i];
            var button = new SKRect(row.Left + i * (width + gap), row.Top, row.Left + i * (width + gap) + width, row.Bottom);
            var on = entities.Where(e => e.State == "on").ToList();
            if (on.Count > 0) ctx.Fill(button, t.Ink, 10); else ctx.Stroke(button, t.Ink, 2, 10);
            var fg = on.Count > 0 ? t.Paper : t.Ink;
            var label = on.Count > 0 ? $"{on.Count} on" : "Off";
            var iconName = DomainIcon(domain, on.Count > 0);
            var contentWidth = 26 + ctx.Measure(label, 14, Weight.Bold);
            var start = button.MidX - contentWidth / 2;
            ctx.Icon(iconName, start + 10, button.MidY, 22, fg);
            ctx.TextMiddle(label, start + 26, button.MidY, 14, Weight.Bold, fg);
            // Any on: turn those off. None on: turn them all on.
            var targets = on.Count > 0 ? on : entities;
            ctx.AddServiceHit(button, new ServiceCall(domain, on.Count > 0 ? "turn_off" : "turn_on", string.Join(",", targets.Select(e => e.EntityId))));
        }
    }

    private static string DomainIcon(string domain, bool on) => domain switch
    {
        "light" => on ? "mdi:lightbulb" : "mdi:lightbulb-outline",
        "fan" => on ? "mdi:fan" : "mdi:fan-off",
        "switch" => on ? "mdi:toggle-switch-variant" : "mdi:toggle-switch-variant-off",
        _ => "mdi:power",
    };

    private static string AlertWord(string deviceClass) => deviceClass switch
    {
        "motion" => "Motion",
        "moisture" => "Leak",
        "occupancy" or "presence" => "Occupied",
        "door" or "window" or "opening" or "garage_door" => "Open",
        "smoke" => "Smoke",
        _ => StateFormatter.Titleize(deviceClass),
    };

    /// <summary>"21.5 °C · 48 %": the area's own sensors if set in HA, else the average of its sensors of each class.</summary>
    public static string SensorLine(RenderContext ctx, Area area, List<EntityState> entities, List<string> classes)
    {
        var parts = new List<string>();
        foreach (var dc in classes)
        {
            var chosen = dc switch { "temperature" => area.TemperatureEntity, "humidity" => area.HumidityEntity, _ => null };
            if (chosen is not null && ctx.State(chosen) is { NumericState: { } v } s)
            {
                parts.Add(StateFormatter.Number(v) + (s.Unit is { } u ? (u == "%" ? " %" : " " + u) : ""));
                continue;
            }
            var sensors = entities.Where(e => e.Domain == "sensor" && e.GetString("device_class") == dc && e.NumericState is not null).ToList();
            if (sensors.Count == 0) continue;
            var unit = sensors[0].Unit;
            var same = sensors.Where(e => e.Unit == unit).ToList();
            parts.Add(StateFormatter.Number(same.Average(e => e.NumericState!.Value)) + (unit is null ? "" : " " + unit));
        }
        return string.Join(" · ", parts);
    }
}

/// <summary>
/// <c>type: entity-filter</c>: shows only the entities whose state passes <c>state_filter</c> (or
/// <c>conditions</c>), in its <c>card</c> (an entities card by default). Hidden when nothing passes
/// and <c>show_empty</c> is false.
/// </summary>
public sealed class EntityFilterCard(JsonElement config) : Card(config)
{
    private readonly List<JsonElement> _items = config.Arr("entities").ToList();
    private Card? _inner;
    private string? _innerKey;

    public override int DefaultGridColumns => Inner(_items).GridColumns;

    /// <summary>The inner card built with every entity, so whatever it needs gets fetched.</summary>
    public override IEnumerable<Card> Children => [Inner(_items)];

    private Card Inner(List<JsonElement> items)
    {
        var key = string.Join("\n", items.Select(i => i.GetRawText()));
        if (_inner is not null && _innerKey == key) return _inner;
        var cardConfig = Config.Obj("card");
        var node = cardConfig.ValueKind == JsonValueKind.Object ? JsonNode.Parse(cardConfig.GetRawText())!.AsObject() : new JsonObject();
        node["type"] ??= "entities";
        // The row options that are only for the filter stay out of the inner card.
        node["entities"] = new JsonArray(items.Select(i =>
        {
            var item = JsonNode.Parse(i.GetRawText())!;
            if (item is JsonObject o) { o.Remove("state_filter"); }
            return item;
        }).ToArray());
        using var doc = JsonDocument.Parse(node.ToJsonString());
        _inner = CardFactory.Create(doc.RootElement.Clone());
        _innerKey = key;
        return _inner;
    }

    private List<JsonElement> Passing(RenderContext ctx) => _items.Where(i => Passes(ctx, i)).ToList();

    private bool Passes(RenderContext ctx, JsonElement item)
    {
        var entityId = item.ValueKind == JsonValueKind.String ? item.GetString() : item.Str("entity");
        var state = ctx.State(entityId);
        if (state is null) return false;
        // Per-entity filters win over the card's own.
        var filters = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("state_filter", out var own) ? own
            : Config.TryGetProperty("state_filter", out var shared) ? shared : default;
        if (filters.ValueKind == JsonValueKind.Array)
            return filters.EnumerateArray().Any(f => FilterMatches(state, f));
        var conditions = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("conditions", out var c) ? c
            : Config.TryGetProperty("conditions", out var cc) ? cc : default;
        if (conditions.ValueKind == JsonValueKind.Array)
            return conditions.EnumerateArray().All(cond => ConditionMet(ctx, state, cond));
        return true;
    }

    /// <summary>A <c>state_filter</c> entry: a plain value, or <c>{value, operator, attribute}</c>.</summary>
    public static bool FilterMatches(EntityState state, JsonElement filter)
    {
        if (filter.ValueKind != JsonValueKind.Object) return Text(filter) == state.State;
        var actual = filter.Str("attribute") is { } attr
            ? state.Attributes.TryGetValue(attr, out var a) ? Text(a) : null
            : state.State;
        if (actual is null || !filter.TryGetProperty("value", out var wanted)) return false;
        var op = filter.Str("operator") ?? "==";
        bool Numbers(Func<double, double, bool> compare) =>
            double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(Text(wanted), NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && compare(x, y);
        return op switch
        {
            "==" => actual == Text(wanted),
            "!=" => actual != Text(wanted),
            "<" => Numbers((x, y) => x < y),
            "<=" => Numbers((x, y) => x <= y),
            ">" => Numbers((x, y) => x > y),
            ">=" => Numbers((x, y) => x >= y),
            "in" => wanted.ValueKind == JsonValueKind.Array && wanted.EnumerateArray().Any(w => Text(w) == actual),
            "not in" => wanted.ValueKind == JsonValueKind.Array && wanted.EnumerateArray().All(w => Text(w) != actual),
            "regex" => Text(wanted) is { } pattern && Regex.IsMatch(actual, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(50)),
            _ => false,
        };
    }

    /// <summary>A card-level condition (state / numeric_state), about the entity being filtered unless it names another.</summary>
    private static bool ConditionMet(RenderContext ctx, EntityState state, JsonElement condition)
    {
        var target = condition.Str("entity") is { } other ? ctx.State(other) : state;
        switch (condition.Str("condition") ?? "state")
        {
            case "and": return condition.Arr("conditions").All(c => ConditionMet(ctx, state, c));
            case "or": return condition.Arr("conditions").Any(c => ConditionMet(ctx, state, c));
            case "state":
                if (condition.TryGetProperty("state", out var want)) return Matches(target?.State, want);
                if (condition.TryGetProperty("state_not", out var not)) return !Matches(target?.State, not);
                return true;
            case "numeric_state":
                if (target?.NumericState is not { } v) return false;
                return (condition.Num("above") is not { } above || v > above) && (condition.Num("below") is not { } below || v < below);
            default: return true;
        }
    }

    private static bool Matches(string? actual, JsonElement wanted) => wanted.ValueKind == JsonValueKind.Array
        ? wanted.EnumerateArray().Any(w => Text(w) == actual)
        : Text(wanted) == actual;

    private static string? Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };

    public override float Measure(RenderContext ctx, float width)
    {
        var passing = Passing(ctx);
        if (passing.Count == 0 && Config.Bool("show_empty") == false) return 0;
        return Inner(passing).Measure(ctx, width);
    }

    public override void Draw(RenderContext ctx, SKRect rect) => Inner(Passing(ctx)).Draw(ctx, rect);
}
