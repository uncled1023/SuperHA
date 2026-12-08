using System.Text.Json.Serialization;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// Source-generated JSON metadata. The Android app is fully trimmed, so typed
/// (de)serialization goes through this context instead of reflection.
/// </summary>
[JsonSerializable(typeof(List<EntityState>))]
[JsonSerializable(typeof(EntityState))]
[JsonSerializable(typeof(List<DashboardInfo>))]
[JsonSerializable(typeof(ConnectionStatus))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
public partial class HaJsonContext : JsonSerializerContext;
