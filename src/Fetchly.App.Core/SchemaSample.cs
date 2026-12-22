using System.Text.Json.Nodes;

namespace Fetchly.App.Core;

/// <summary>Builds a starting request body from a JSON schema. Bounded, so recursive schemas are cut short.</summary>
internal sealed class SchemaSample(Func<JsonNode?, JsonNode?> resolve)
{
    private const int MaximumDepth = 8;
    private int remaining = 500;

    public JsonNode? Create(JsonNode? schema) => Create(schema, 0);

    private JsonNode? Create(JsonNode? node, int depth)
    {
        if (depth > MaximumDepth || remaining-- <= 0) return null;
        JsonObject? schema;
        // An unusable schema only costs the generated body, never the import.
        try { schema = resolve(node) as JsonObject; }
        catch (InvalidDataException) { return null; }
        if (schema is null) return null;

        var fixedValue = schema["example"] ?? (schema["examples"] as JsonArray)?.FirstOrDefault() ??
            schema["default"] ?? schema["const"] ?? (schema["enum"] as JsonArray)?.FirstOrDefault();
        if (fixedValue is not null) return fixedValue.DeepClone();

        if (schema["properties"] is JsonObject || schema["allOf"] is JsonArray)
        {
            var result = new JsonObject();
            foreach (var part in schema["allOf"] as JsonArray ?? [])
                if (Create(part, depth + 1) is JsonObject merged)
                    foreach (var (name, value) in merged) result[name] = value?.DeepClone();
            foreach (var (name, property) in schema["properties"] as JsonObject ?? [])
                if ((property as JsonObject)?["readOnly"]?.ToString() != "true" && Create(property, depth + 1) is { } value)
                    result[name] = value;
            return result;
        }
        if ((schema["oneOf"] ?? schema["anyOf"]) is JsonArray options)
            return options.Select(option => Create(option, depth + 1)).FirstOrDefault(value => value is not null);

        // OpenAPI 3.1 allows a list of types, commonly to add null.
        var type = schema["type"] is JsonArray types
            ? types.Select(item => item?.ToString()).FirstOrDefault(item => item != "null")
            : schema["type"]?.ToString();
        return type switch
        {
            "object" => new JsonObject(),
            "array" => Create(schema["items"], depth + 1) is { } item ? new JsonArray(item) : new JsonArray(),
            "boolean" => JsonValue.Create(true),
            "integer" or "number" => schema["minimum"]?.DeepClone() ?? JsonValue.Create(1),
            "string" => JsonValue.Create(schema["format"]?.ToString() switch
            {
                "date" => "2025-01-31",
                "date-time" => "2025-01-31T09:30:00Z",
                "uuid" => "3fa85f64-5717-4562-b3fc-2c963f66afa6",
                "email" => "user@example.com",
                "uri" or "url" => "https://example.com",
                _ => "string"
            }),
            _ => null
        };
    }
}
