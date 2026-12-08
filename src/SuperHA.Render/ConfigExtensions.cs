using System.Globalization;
using System.Text.Json;

namespace SuperHA.Render;

/// <summary>Forgiving accessors for Lovelace YAML-as-JSON, where any field may be missing or oddly typed.</summary>
public static class ConfigExtensions
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    public static double? Num(this JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => null,
        };
    }

    public static bool? Bool(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : null;

    public static JsonElement Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    public static IEnumerable<JsonElement> Arr(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray() : [];

    /// <summary>Every entity id mentioned anywhere in a config subtree, in order (for the fallback card).</summary>
    public static List<string> FindEntityIds(this JsonElement e)
    {
        var found = new List<string>();
        Walk(e, inEntities: false);
        return found.Distinct().ToList();

        void Walk(JsonElement node, bool inEntities)
        {
            switch (node.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in node.EnumerateObject())
                    {
                        if (p.Name is "entity" or "entity_id" && p.Value.ValueKind == JsonValueKind.String)
                            Add(p.Value.GetString());
                        else
                            Walk(p.Value, p.Name == "entities");
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in node.EnumerateArray()) Walk(item, inEntities);
                    break;
                case JsonValueKind.String when inEntities:
                    Add(node.GetString());
                    break;
            }
        }

        void Add(string? id)
        {
            if (LooksLikeEntity(id)) found.Add(id!);
        }
    }

    private static bool LooksLikeEntity(string? s) =>
        s is { Length: > 2 } && s.IndexOf('.') is > 0 and var dot && dot < s.Length - 1 && !s.Contains(' ');
}
