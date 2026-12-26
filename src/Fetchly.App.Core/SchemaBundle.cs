using System.Text.Json.Nodes;

namespace Fetchly.App.Core;

/// <summary>Copies a response schema out of an API definition, together with the schemas it refers to.</summary>
internal sealed class SchemaBundle(JsonObject root)
{
    private const int MaximumLength = 64 * 1024;
    private int remaining = 2 * 1024 * 1024;

    /// <summary>Returns an empty text for a schema that is too large or that cannot be checked completely.</summary>
    public string Create(JsonNode? schema)
    {
        if (schema is not JsonObject { Count: > 0 } source) return "";
        var result = (JsonObject)source.DeepClone();
        var copied = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(References(source));
        var size = 0;
        while (pending.TryDequeue(out var reference))
        {
            if (!copied.Add(reference)) continue;
            var segments = reference.StartsWith("#/", StringComparison.Ordinal) ? reference[2..].Split('/') : [];
            JsonNode? target = root;
            foreach (var segment in segments) target = (target as JsonObject)?[Decode(segment)];
            // Other places, such as another response, would need their surroundings copied as well.
            var known = segments is ["components", "schemas", _] or ["definitions", _];
            if (!known || target is not JsonObject found || (size += found.ToJsonString().Length) > MaximumLength) return "";
            var parent = result;
            foreach (var segment in segments[..^1])
            {
                if (parent[segment] is not JsonObject next) parent[segment] = next = [];
                parent = next;
            }
            parent[Decode(segments[^1])] = found.DeepClone();
            foreach (var nested in References(found)) pending.Enqueue(nested);
        }
        var text = result.ToJsonString();
        if (text.Length > MaximumLength || text.Length > remaining) return "";
        try { JsonSchema.Parse(text); }
        catch (InvalidDataException) { return ""; }
        remaining -= text.Length;
        return text;
    }

    private static string Decode(string segment) => Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~");

    private static IEnumerable<string> References(JsonNode? node) => node switch
    {
        JsonObject map => map.SelectMany(pair => pair.Key == "$ref" && pair.Value is JsonValue value && value.TryGetValue<string>(out var text)
            ? [text] : References(pair.Value)),
        JsonArray list => list.SelectMany(References),
        _ => []
    };
}
