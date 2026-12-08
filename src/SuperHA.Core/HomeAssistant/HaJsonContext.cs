using System.Text.Json.Serialization;
using SuperHA.Core.Dashboard;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// Source-generated JSON metadata. The Android app is fully trimmed, so all
/// (de)serialization goes through this context instead of reflection.
/// </summary>
[JsonSerializable(typeof(List<EntityState>))]
[JsonSerializable(typeof(EntityState))]
[JsonSerializable(typeof(ServiceTarget))]
[JsonSerializable(typeof(DashboardConfig))]
[JsonSourceGenerationOptions(WriteIndented = false)]
public partial class HaJsonContext : JsonSerializerContext;

/// <summary>Body for <c>POST /api/services/{domain}/{service}</c>.</summary>
public sealed record ServiceTarget([property: JsonPropertyName("entity_id")] string EntityId);
