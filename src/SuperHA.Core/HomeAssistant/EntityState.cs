using System.Text.Json;
using System.Text.Json.Serialization;

namespace SuperHA.Core.HomeAssistant;

/// <summary>One entity's state, as in HA's <c>get_states</c> result and <c>state_changed</c> events.</summary>
public sealed record EntityState
{
    [JsonPropertyName("entity_id")]
    public required string EntityId { get; init; }

    [JsonPropertyName("state")]
    public string State { get; init; } = "";

    [JsonPropertyName("attributes")]
    public Dictionary<string, JsonElement> Attributes { get; init; } = new();

    [JsonPropertyName("last_changed")]
    public DateTimeOffset LastChanged { get; init; }

    [JsonPropertyName("last_updated")]
    public DateTimeOffset LastUpdated { get; init; }

    /// <summary>The part of the entity id before the dot, e.g. <c>light</c>.</summary>
    [JsonIgnore]
    public string Domain => EntityId.Split('.', 2)[0];

    [JsonIgnore]
    public string FriendlyName => GetString("friendly_name") ?? EntityId;

    [JsonIgnore]
    public string? Unit => GetString("unit_of_measurement");

    [JsonIgnore]
    public bool IsAvailable => State is not ("unavailable" or "unknown");

    public string? GetString(string attribute) =>
        Attributes.TryGetValue(attribute, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public double? GetNumber(string attribute) =>
        Attributes.TryGetValue(attribute, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public double? NumericState =>
        double.TryParse(State, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)
            ? d : null;

    public static EntityState? FromJson(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object ? element.Deserialize(HaJsonContext.Default.EntityState) : null;
}
