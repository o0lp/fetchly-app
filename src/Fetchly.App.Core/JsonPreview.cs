using System.Text.Encodings.Web;
using System.Text.Json;

namespace Fetchly.App.Core;

public enum JsonTokenKind { Plain, Key, String, Literal }
public sealed record JsonToken(string Text, JsonTokenKind Kind);

/// <summary>One formatted line. Path is the assertion-style path of the value that starts on the line.</summary>
public sealed record JsonLine(string Path, IReadOnlyList<JsonToken> Tokens);

public static class JsonPreview
{
    private static readonly JsonSerializerOptions KeyOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Indents JSON for display, or returns null when the text is not valid JSON.</summary>
    public static IReadOnlyList<JsonLine>? Format(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var lines = new List<JsonLine>();
            Write(document.RootElement, "$", 0, null, "", lines);
            return lines;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Indents valid JSON and returns any other text unchanged.</summary>
    public static string Indent(string text) => Format(text) is { } lines
        ? string.Join('\n', lines.Select(line => string.Concat(line.Tokens.Select(token => token.Text))))
        : text;

    private static void Write(JsonElement value, string path, int depth, string? key, string suffix, List<JsonLine> lines)
    {
        var tokens = new List<JsonToken>();
        if (depth > 0) tokens.Add(new(new string(' ', depth * 2), JsonTokenKind.Plain));
        if (key is not null)
        {
            tokens.Add(new(JsonSerializer.Serialize(key, KeyOptions), JsonTokenKind.Key));
            tokens.Add(new(": ", JsonTokenKind.Plain));
        }
        lines.Add(new(path, tokens));

        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
        {
            tokens.Add(new(value.GetRawText(), value.ValueKind == JsonValueKind.String ? JsonTokenKind.String : JsonTokenKind.Literal));
            if (suffix.Length > 0) tokens.Add(new(suffix, JsonTokenKind.Plain));
            return;
        }

        var isObject = value.ValueKind == JsonValueKind.Object;
        var (open, close) = isObject ? ("{", "}") : ("[", "]");
        var remaining = isObject ? value.EnumerateObject().Count() : value.GetArrayLength();
        if (remaining == 0)
        {
            tokens.Add(new(open + close + suffix, JsonTokenKind.Plain));
            return;
        }

        tokens.Add(new(open, JsonTokenKind.Plain));
        if (isObject)
            foreach (var property in value.EnumerateObject())
                Write(property.Value, JsonPath.Child(path, property.Name), depth + 1, property.Name, --remaining > 0 ? "," : "", lines);
        else
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
                Write(item, $"{path}[{index++}]", depth + 1, null, --remaining > 0 ? "," : "", lines);
        }
        lines.Add(new("", [new(new string(' ', depth * 2) + close + suffix, JsonTokenKind.Plain)]));
    }
}
