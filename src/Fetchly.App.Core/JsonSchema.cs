using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Fetchly.App.Core;

/// <summary>
/// Checks JSON against a schema, as used by OpenAPI 3.0 and 3.1 and by JSON Schema. A keyword that is not supported is
/// rejected rather than ignored, so a check cannot pass because part of its schema was skipped.
/// </summary>
public sealed class JsonSchema
{
    private const int MaximumDepth = 64;
    private const int MaximumErrors = 20;
    private const int MaximumSteps = 2_000_000;
    private static readonly string[] Types = ["object", "array", "string", "number", "integer", "boolean", "null"];
    private static readonly HashSet<string> Single = ["not", "if", "then", "else", "contains", "propertyNames", "additionalProperties", "items"];
    private static readonly HashSet<string> Lists = ["allOf", "anyOf", "oneOf", "prefixItems"];
    private static readonly HashSet<string> Maps = ["properties", "patternProperties", "$defs", "definitions"];
    private static readonly HashSet<string> Values =
    [
        "$ref", "type", "nullable", "enum", "const", "required", "minItems", "maxItems", "uniqueItems", "minContains", "maxContains",
        "minLength", "maxLength", "pattern", "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf",
        "minProperties", "maxProperties", "dependentRequired", "format"
    ];
    private static readonly HashSet<string> Annotations =
    [
        "title", "description", "default", "example", "examples", "readOnly", "writeOnly", "deprecated", "xml", "discriminator",
        "externalDocs", "$schema", "$id", "$comment", "components", "contentMediaType", "contentEncoding"
    ];

    private readonly JsonNode root;
    private readonly Dictionary<string, Regex> patterns = new(StringComparer.Ordinal);
    private int steps;

    private JsonSchema(JsonNode root) => this.root = root;

    /// <summary>Reads a schema and checks that every part of it can be applied.</summary>
    public static JsonSchema Parse(string text)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(text); }
        catch (JsonException ex) { throw new InvalidDataException("The schema is not valid JSON.", ex); }
        if (node is null) throw new InvalidDataException("The schema must be a JSON object.");
        var schema = new JsonSchema(node);
        try { schema.Inspect(node, "#", 0, []); }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or OverflowException or ArgumentException)
        {
            throw new InvalidDataException("A schema keyword has a value of the wrong type.", ex);
        }
        return schema;
    }

    /// <summary>Lists what does not match, each with its path below the given one. Empty means valid.</summary>
    public IReadOnlyList<string> Validate(JsonElement value, string path = "$")
    {
        var errors = new List<string>();
        steps = 0;
        Check(root, value, path, errors, 0);
        return errors.Count <= MaximumErrors ? errors : [.. errors.Take(MaximumErrors), $"and {errors.Count - MaximumErrors} more."];
    }

    private void Inspect(JsonNode? node, string at, int depth, HashSet<string> visited)
    {
        if (depth > MaximumDepth) throw new InvalidDataException("The schema is nested too deeply.");
        if (node is JsonValue flag && flag.TryGetValue<bool>(out _)) return;
        if (node is not JsonObject schema) throw new InvalidDataException($"Expected a schema at {at}.");
        foreach (var (key, value) in schema)
        {
            var next = $"{at}/{key}";
            if (Single.Contains(key)) Inspect(value, next, depth + 1, visited);
            else if (Lists.Contains(key))
            {
                if (value is not JsonArray { Count: > 0 } list) throw new InvalidDataException($"Expected a list of schemas at {next}.");
                foreach (var item in list) Inspect(item, next, depth + 1, visited);
            }
            else if (Maps.Contains(key))
            {
                if (value is not JsonObject map) throw new InvalidDataException($"Expected schemas by name at {next}.");
                foreach (var (name, item) in map)
                {
                    if (key == "patternProperties") Pattern(name);
                    Inspect(item, $"{next}/{name}", depth + 1, visited);
                }
            }
            else if (Values.Contains(key)) InspectValue(key, value, next, depth, visited);
            else if (!Annotations.Contains(key) && !key.StartsWith("x-", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Schema keyword '{key}' at {at} is not supported.");
        }
    }

    private void InspectValue(string key, JsonNode? value, string at, int depth, HashSet<string> visited)
    {
        var valid = key switch
        {
            "enum" => value is JsonArray { Count: > 0 },
            "const" => true,
            "required" => value is JsonArray names && names.All(IsText),
            "dependentRequired" => value is JsonObject map && map.All(pair => pair.Value is JsonArray items && items.All(IsText)),
            "nullable" or "uniqueItems" => IsKind(value, JsonValueKind.True, JsonValueKind.False),
            "exclusiveMinimum" or "exclusiveMaximum" => IsKind(value, JsonValueKind.True, JsonValueKind.False, JsonValueKind.Number),
            "minimum" or "maximum" => IsKind(value, JsonValueKind.Number),
            "multipleOf" => IsKind(value, JsonValueKind.Number) && Number(value) > 0,
            "type" => (value is JsonArray types ? types.Count > 0 && types.All(IsText) : IsText(value)) && TypesOf(value).All(Types.Contains),
            "$ref" or "pattern" or "format" => IsText(value),
            _ => IsKind(value, JsonValueKind.Number) && Number(value) is >= 0 and <= int.MaxValue && Number(value) % 1 == 0
        };
        if (!valid) throw new InvalidDataException($"The schema value at {at} is not valid.");
        if (key == "pattern") Pattern(value!.GetValue<string>());
        if (key != "$ref") return;
        var reference = value!.GetValue<string>();
        if (visited.Add(reference)) Inspect(Resolve(reference), reference, depth + 1, visited);
    }

    private void Check(JsonNode? node, JsonElement value, string path, List<string> errors, int depth)
    {
        // Schemas that combine references to themselves grow without a useful end.
        if (++steps > MaximumSteps) throw new InvalidDataException("The schema is too complex to evaluate.");
        if (depth > MaximumDepth * 2)
        {
            errors.Add($"{path}: the schema refers to itself without end.");
            return;
        }
        if (node is JsonValue flag)
        {
            if (!flag.GetValue<bool>()) errors.Add($"{path}: is not allowed.");
            return;
        }
        var schema = (JsonObject)node!;
        void Fail(string text) => errors.Add($"{path}: {text}");
        bool Matches(JsonNode? other, JsonElement item)
        {
            var found = new List<string>();
            Check(other, item, path, found, depth + 1);
            return found.Count == 0;
        }

        // OpenAPI 3.0 allows null next to any other keyword.
        if (value.ValueKind == JsonValueKind.Null && Flag(schema, "nullable")) return;
        if (schema["$ref"] is { } reference) Check(Resolve(reference.GetValue<string>()), value, path, errors, depth + 1);
        if (schema["type"] is { } type)
        {
            var allowed = TypesOf(type).ToArray();
            if (!allowed.Any(name => IsType(value, name)))
            {
                Fail($"expected {string.Join(" or ", allowed)}, received {TypeName(value)}.");
                return;
            }
        }
        if (schema["enum"] is JsonArray options && !options.Any(option => Same(option, value))) Fail($"must be one of {Shorten(options.ToJsonString())}.");
        if (schema.TryGetPropertyValue("const", out var constant) && !Same(constant, value)) Fail($"must be {Shorten(constant?.ToJsonString() ?? "null")}.");

        foreach (var part in schema["allOf"] as JsonArray ?? []) Check(part, value, path, errors, depth + 1);
        if (schema["anyOf"] is JsonArray any && !any.Any(part => Matches(part, value))) Fail("does not match any of the allowed schemas.");
        if (schema["oneOf"] is JsonArray one && one.Count(part => Matches(part, value)) is var matches and not 1)
            Fail($"must match exactly one of the allowed schemas, but matches {matches}.");
        if (schema["not"] is { } not && Matches(not, value)) Fail("matches a schema that is not allowed.");
        if (schema["if"] is { } condition && schema[Matches(condition, value) ? "then" : "else"] is { } branch)
            Check(branch, value, path, errors, depth + 1);

        switch (value.ValueKind)
        {
            case JsonValueKind.Object: CheckObject(schema, value, path, errors, depth, Matches); break;
            case JsonValueKind.Array: CheckArray(schema, value, path, errors, depth, Matches); break;
            case JsonValueKind.String: CheckText(schema, value.GetString()!, Fail); break;
            case JsonValueKind.Number: CheckNumber(schema, value, Fail); break;
        }
    }

    private void CheckObject(JsonObject schema, JsonElement value, string path, List<string> errors, int depth, Func<JsonNode?, JsonElement, bool> matches)
    {
        void Fail(string text) => errors.Add($"{path}: {text}");
        var properties = schema["properties"] as JsonObject;
        var present = value.EnumerateObject().ToArray();
        foreach (var name in Names(schema["required"]))
            // A response leaves out write-only properties, such as a password.
            if (!value.TryGetProperty(name, out _) && !IsWriteOnly(properties?[name])) Fail($"required property '{name}' is missing.");
        foreach (var (name, needed) in schema["dependentRequired"] as JsonObject ?? [])
            if (value.TryGetProperty(name, out _))
                foreach (var other in Names(needed).Where(other => !value.TryGetProperty(other, out _)))
                    Fail($"property '{other}' is required with '{name}'.");
        if (Limit(schema, "minProperties") is { } minimum && present.Length < minimum) Fail($"needs at least {minimum} properties.");
        if (Limit(schema, "maxProperties") is { } maximum && present.Length > maximum) Fail($"allows at most {maximum} properties.");
        foreach (var property in present)
        {
            var known = false;
            var at = JsonPath.Child(path, property.Name);
            if (properties is not null && properties.TryGetPropertyValue(property.Name, out var own))
            {
                known = true;
                Check(own, property.Value, at, errors, depth + 1);
            }
            foreach (var (pattern, part) in schema["patternProperties"] as JsonObject ?? [])
                if (Pattern(pattern).IsMatch(property.Name))
                {
                    known = true;
                    Check(part, property.Value, at, errors, depth + 1);
                }
            if (!known && schema["additionalProperties"] is { } additional) Check(additional, property.Value, at, errors, depth + 1);
            if (schema["propertyNames"] is { } names && !matches(names, JsonSerializer.SerializeToElement(property.Name)))
                Fail($"property name '{property.Name}' is not allowed.");
        }
    }

    private void CheckArray(JsonObject schema, JsonElement value, string path, List<string> errors, int depth, Func<JsonNode?, JsonElement, bool> matches)
    {
        void Fail(string text) => errors.Add($"{path}: {text}");
        var items = value.EnumerateArray().ToArray();
        if (Limit(schema, "minItems") is { } minimum && items.Length < minimum) Fail($"needs at least {minimum} items, received {items.Length}.");
        if (Limit(schema, "maxItems") is { } maximum && items.Length > maximum) Fail($"allows at most {maximum} items, received {items.Length}.");
        if (Flag(schema, "uniqueItems") && items.Select(item => Canonical(item)).Distinct(StringComparer.Ordinal).Count() != items.Length)
            Fail("items must be unique.");
        var first = schema["prefixItems"] as JsonArray;
        for (var index = 0; index < items.Length; index++)
            if ((index < first?.Count ? first[index] : schema["items"]) is { } part)
                Check(part, items[index], $"{path}[{index}]", errors, depth + 1);
        if (schema["contains"] is not { } contains) return;
        var found = items.Count(item => matches(contains, item));
        var least = Limit(schema, "minContains") ?? 1;
        if (found < least) Fail($"needs at least {least} matching items, received {found}.");
        if (Limit(schema, "maxContains") is { } most && found > most) Fail($"allows at most {most} matching items, received {found}.");
    }

    private void CheckText(JsonObject schema, string text, Action<string> fail)
    {
        var length = text.EnumerateRunes().Count();
        if (Limit(schema, "minLength") is { } minimum && length < minimum) fail($"needs at least {minimum} characters.");
        if (Limit(schema, "maxLength") is { } maximum && length > maximum) fail($"allows at most {maximum} characters.");
        if (schema["pattern"] is { } pattern && !Pattern(pattern.GetValue<string>()).IsMatch(text)) fail($"does not match the pattern {pattern}.");
        if (schema["format"] is { } format && !HasFormat(text, format.GetValue<string>())) fail($"is not a valid {format}.");
    }

    private static void CheckNumber(JsonObject schema, JsonElement value, Action<string> fail)
    {
        var number = value.GetDouble();
        var precise = value.TryGetDecimal(out var exact);
        int? Compare(JsonNode? limit) => limit is null ? null
            : precise && TryDecimal(limit, out var other) ? exact.CompareTo(other) : number.CompareTo(Number(limit));
        // OpenAPI 3.0 writes exclusive limits as true or false, and later versions as a number.
        var minimum = schema["minimum"];
        var maximum = schema["maximum"];
        if (Compare(minimum) is { } low && (low < 0 || low == 0 && Flag(schema, "exclusiveMinimum")))
            fail($"must be {(Flag(schema, "exclusiveMinimum") ? "more than" : "at least")} {minimum}.");
        if (Compare(maximum) is { } high && (high > 0 || high == 0 && Flag(schema, "exclusiveMaximum")))
            fail($"must be {(Flag(schema, "exclusiveMaximum") ? "less than" : "at most")} {maximum}.");
        if (IsKind(schema["exclusiveMinimum"], JsonValueKind.Number) && Compare(schema["exclusiveMinimum"]) <= 0) fail($"must be more than {schema["exclusiveMinimum"]}.");
        if (IsKind(schema["exclusiveMaximum"], JsonValueKind.Number) && Compare(schema["exclusiveMaximum"]) >= 0) fail($"must be less than {schema["exclusiveMaximum"]}.");
        if (schema["multipleOf"] is not { } step) return;
        var multiple = precise && TryDecimal(step, out var size) && size > 0 ? exact % size == 0
            : Math.Abs(number / Number(step) - Math.Round(number / Number(step))) < 1e-9;
        if (!multiple) fail($"must be a multiple of {step}.");
    }

    private static bool HasFormat(string text, string format)
    {
        var culture = CultureInfo.InvariantCulture;
        return format switch
        {
            "date-time" => Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2}[Tt]\d{2}:\d{2}:\d{2}(\.\d+)?([Zz]|[+-]\d{2}:\d{2})\z", RegexOptions.None, TimeSpan.FromSeconds(1)) &&
                DateTimeOffset.TryParse(Regex.Replace(text, @"\.\d+", "", RegexOptions.None, TimeSpan.FromSeconds(1)), culture, DateTimeStyles.None, out _),
            "date" => DateOnly.TryParseExact(text, "yyyy-MM-dd", culture, DateTimeStyles.None, out _),
            "uuid" => Guid.TryParseExact(text, "D", out _),
            "email" => Regex.IsMatch(text, @"^[^@\s]+@[^@\s]+\z", RegexOptions.None, TimeSpan.FromSeconds(1)),
            "uri" or "url" => Regex.IsMatch(text, "^[A-Za-z][A-Za-z0-9+.-]*:", RegexOptions.None, TimeSpan.FromSeconds(1)) && Uri.TryCreate(text, UriKind.Absolute, out _),
            "ipv4" => text.Count(character => character == '.') == 3 && IPAddress.TryParse(text, out var four) && four.ToString() == text,
            "ipv6" => text.Contains(':') && IPAddress.TryParse(text, out _),
            // Other formats, such as int32 or password, describe a value without limiting it here.
            _ => true
        };
    }

    private JsonNode? Resolve(string reference)
    {
        if (reference != "#" && !reference.StartsWith("#/", StringComparison.Ordinal))
            throw new InvalidDataException($"Schema reference '{reference}' is outside the schema.");
        var node = root;
        foreach (var segment in reference.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~");
            node = node is JsonObject map && map.TryGetPropertyValue(name, out var next) ? next
                : node is JsonArray list && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < list.Count ? list[index]
                : throw new InvalidDataException($"Schema reference '{reference}' was not found.");
        }
        return node;
    }

    private bool IsWriteOnly(JsonNode? node)
    {
        for (var step = 0; step < 16 && node is JsonObject schema; step++)
        {
            if (Flag(schema, "writeOnly")) return true;
            node = schema["$ref"] is { } reference ? Resolve(reference.GetValue<string>()) : null;
        }
        return false;
    }

    private Regex Pattern(string text)
    {
        if (patterns.TryGetValue(text, out var pattern)) return pattern;
        try { return patterns[text] = new Regex(text, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); }
        catch (ArgumentException ex) { throw new InvalidDataException($"Schema pattern '{text}' is not a valid regular expression.", ex); }
    }

    private static bool IsType(JsonElement value, string type) => type switch
    {
        // 1.0 is an integer in JSON Schema.
        "integer" => value.ValueKind == JsonValueKind.Number && (value.TryGetDecimal(out var number) ? number % 1 == 0 : value.GetDouble() % 1 == 0),
        _ => TypeName(value) == type
    };

    private static string TypeName(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.String => "string",
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => "null"
    };

    private static IEnumerable<string> TypesOf(JsonNode? type) =>
        type is JsonArray list ? list.Select(item => item!.GetValue<string>()) : [type!.GetValue<string>()];

    private static IEnumerable<string> Names(JsonNode? node) => (node as JsonArray ?? []).Select(item => item!.GetValue<string>());
    private static bool IsText(JsonNode? node) => IsKind(node, JsonValueKind.String);
    private static bool IsKind(JsonNode? node, params JsonValueKind[] kinds) => node is not null && kinds.Contains(node.GetValueKind());
    private static bool Flag(JsonObject schema, string name) => IsKind(schema[name], JsonValueKind.True);
    private static int? Limit(JsonObject schema, string name) => schema[name] is { } value ? (int)Number(value) : null;
    private static double Number(JsonNode? node) => double.Parse(node!.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
    private static bool TryDecimal(JsonNode node, out decimal value) =>
        decimal.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    private static bool Same(JsonNode? node, JsonElement value) =>
        Canonical(JsonSerializer.SerializeToElement(node)) == Canonical(value);
    private static string Shorten(string text) => text.Length <= 200 ? text : text[..200] + "...";

    /// <summary>The same text for equal values, whatever their property order or number notation.</summary>
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(',', value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(',', value.EnumerateArray().Select(Canonical)) + "]",
        JsonValueKind.String => JsonSerializer.Serialize(value.GetString()),
        JsonValueKind.Number when value.TryGetDecimal(out var number) => number.ToString("0.############################", CultureInfo.InvariantCulture),
        JsonValueKind.Number => value.GetDouble().ToString("R", CultureInfo.InvariantCulture),
        _ => value.GetRawText()
    };
}
