using System.Text.Json;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Core.Dashboard;

/// <summary>What the board shows. Stored as JSON in the app's private preferences.</summary>
public sealed record DashboardConfig
{
    public string Title { get; init; } = "Home";

    /// <summary>How often to poll Home Assistant. E-ink is slow and battery matters, so keep this modest.</summary>
    public int RefreshSeconds { get; init; } = 60;

    public List<TileConfig> Tiles { get; init; } = [];

    public string ToJson() => JsonSerializer.Serialize(this, HaJsonContext.Default.DashboardConfig);

    public static DashboardConfig FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new DashboardConfig();
        try
        {
            return JsonSerializer.Deserialize(json, HaJsonContext.Default.DashboardConfig) ?? new DashboardConfig();
        }
        catch (JsonException)
        {
            return new DashboardConfig();
        }
    }

    /// <summary>Builds tiles from text with one entity id per line (blank lines and <c>#</c> comments ignored).</summary>
    public static List<TileConfig> ParseEntityList(string text) =>
        text.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => new TileConfig(l))
            .ToList();
}

/// <param name="EntityId">e.g. <c>sensor.living_room_temperature</c></param>
/// <param name="Label">Overrides the entity's friendly name when set.</param>
public sealed record TileConfig(string EntityId, string? Label = null);
