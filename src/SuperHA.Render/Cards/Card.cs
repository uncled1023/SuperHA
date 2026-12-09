using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Cards;

/// <summary>
/// A Lovelace card redrawn for e-ink. Each card reads the same config HA uses, so a dashboard
/// built in HA's editor works unchanged. All sizes are layout units (see <see cref="Theme"/>).
/// </summary>
public abstract class Card(JsonElement config)
{
    public JsonElement Config { get; } = config;

    public string Type => Config.Str("type") ?? "";

    /// <summary>Height needed at <paramref name="width"/>. Zero means "draw nothing" (e.g. a failed condition).</summary>
    public abstract float Measure(RenderContext ctx, float width);

    public abstract void Draw(RenderContext ctx, SKRect rect);

    /// <summary>Cards inside this one (stacks, grids, conditional), so data needs can be found anywhere.</summary>
    public virtual IEnumerable<Card> Children => [];

    /// <summary>Data this card wants fetched before drawing (calendar events, history, forecasts).</summary>
    public virtual IEnumerable<DataNeed> Needs => [];

    /// <summary>
    /// Entities this card draws that aren't named in its config (an area card's lights, from the area
    /// registry). With the config's own entity ids they say which state changes need a redraw.
    /// </summary>
    public virtual IEnumerable<string> ExtraEntities(RenderData data) => [];

    /// <summary>Needs that depend on live states (a media player's current artwork). Defaults to <see cref="Needs"/>.</summary>
    public virtual IEnumerable<DataNeed> NeedsFor(Func<string, EntityState?> state) => Needs;

    /// <summary>Default width in a sections view's 12-column grid, used when the card has no grid_options.</summary>
    public virtual int DefaultGridColumns => 12;

    /// <summary>Width in a sections view's 12-column grid.</summary>
    public int GridColumns
    {
        get
        {
            var grid = Config.Obj("grid_options");
            if (grid.ValueKind == JsonValueKind.Object && grid.TryGetProperty("columns", out var c))
            {
                if (c.ValueKind == JsonValueKind.String && c.GetString() == "full") return 12;
                if (c.ValueKind == JsonValueKind.Number) return Math.Clamp(c.GetInt32(), 1, 12);
            }
            // Pre-2024.11 configs used a 4-column grid.
            if (Config.Obj("layout_options").Num("grid_columns") is { } old) return Math.Clamp((int)old * 3, 1, 12);
            return DefaultGridColumns;
        }
    }

    /// <summary>What a tap on this entity does: the card's tap_action if set, otherwise toggle when that makes sense.</summary>
    protected static TapAction ResolveTap(JsonElement config, EntityState? state)
    {
        if (state is null) return TapAction.None;
        var action = config.Obj("tap_action").Str("action");
        return action switch
        {
            "toggle" => TapAction.Toggle,
            null or "more-info" or "default" when StateFormatter.IsToggleable(state) => TapAction.Toggle,
            _ => TapAction.None,
        };
    }

    /// <summary>The entity reference used by single-entity cards, with the card's own name override.</summary>
    protected (string? EntityId, string? Name) EntityConfig => (Config.Str("entity"), Config.Str("name"));
}

/// <summary>One row/item in an <c>entities</c>/<c>glance</c> list: a plain id or <c>{entity, name, type}</c>.</summary>
public sealed record EntityRef(string? EntityId, string? Name, string? RowType, JsonElement Config)
{
    public static EntityRef Parse(JsonElement item) => item.ValueKind == JsonValueKind.String
        ? new EntityRef(item.GetString(), null, null, default)
        : new EntityRef(item.Str("entity"), item.Str("name"), item.Str("type"), item);

    public string DisplayName(EntityState? state) => Name ?? state?.FriendlyName ?? EntityId ?? "";
}

public static class CardFactory
{
    public static Card Create(JsonElement config)
    {
        var type = config.Str("type") ?? "";
        try
        {
            return type switch
            {
                "entities" => new EntitiesCard(config),
                "glance" => new GlanceCard(config),
                "tile" => new TileCard(config),
                "button" => new ButtonCard(config),
                "heading" => new HeadingCard(config),
                "markdown" => new MarkdownCard(config),
                "entity" or "sensor" => new EntityCard(config),
                "gauge" => new GaugeCard(config),
                "thermostat" => new ThermostatCard(config),
                "vertical-stack" => new VerticalStackCard(config),
                "horizontal-stack" => new HorizontalStackCard(config),
                "grid" => new GridCard(config),
                "conditional" => new ConditionalCard(config),
                "custom:vertical-stack-in-card" or "custom:stack-in-card" => new StackInCard(config),
                "custom:multiple-entity-row" => new MultipleEntityRowCard(config),
                "custom:banner-card" => new BannerCard(config),
                "custom:teamtracker-card" => new TeamTrackerCard(config),
                "energy-date-selection" => new EnergyDateCard(config),
                "energy-usage-graph" => new EnergyUsageCard(config),
                "energy-sankey" => new EnergySankeyCard(config),
                "energy-distribution" => new EnergyDistributionCard(config),
                "energy-solar-graph" => new EnergySolarGraphCard(config),
                "energy-gas-graph" => new EnergyGasGraphCard(config),
                "energy-water-graph" => new EnergyWaterGraphCard(config),
                "energy-devices-graph" => new EnergyDevicesGraphCard(config),
                "energy-devices-detail-graph" => new EnergyDevicesDetailCard(config),
                "energy-sources-table" => new EnergySourcesTableCard(config),
                "energy-self-sufficiency-gauge" or "energy-solar-consumed-gauge" or "energy-carbon-consumed-gauge" or "energy-grid-neutrality-gauge"
                    => new EnergyGaugeCard(config),
                "custom:webrtc-camera" or "picture-entity" or "picture-glance" => new CameraCard(config),
                "history-graph" => new HistoryGraphCard(config),
                "custom:mini-graph-card" => new MiniGraphCard(config),
                "weather-forecast" => new WeatherForecastCard(config),
                "clock" => new ClockCard(config),
                "light" => new LightCard(config),
                "humidifier" => new HumidifierCard(config),
                "media-control" => new MediaControlCard(config),
                "plant-status" => new PlantStatusCard(config),
                "alarm-panel" => new AlarmPanelCard(config),
                "statistic" => new StatisticCard(config),
                "statistics-graph" => new StatisticsGraphCard(config),
                "todo-list" or "shopping-list" => new TodoListCard(config),
                "logbook" => new LogbookCard(config),
                "area" => new AreaCard(config),
                "entity-filter" => new EntityFilterCard(config),
                "calendar" or "custom:atomic-calendar-revive" or "custom:calendar-card-pro" or "custom:week-planner-card"
                    => new AgendaCard(config),
                // Popular custom cards that are tiles in all but looks.
                "custom:mushroom-entity-card" or "custom:mushroom-light-card" or "custom:mushroom-fan-card"
                    or "custom:mushroom-cover-card" or "custom:mushroom-lock-card" => new TileCard(config),
                _ => new FallbackCard(config),
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new FallbackCard(config, ex.Message);
        }
    }

    public static List<Card> CreateAll(IEnumerable<JsonElement> configs) => configs.Select(Create).ToList();
}
