using System.Text.Json;

namespace Fetchly.App.Core;

/// <summary>A response value kept as a variable. Exactly one of Path and Header is set.</summary>
public sealed record Capture(string Name, string? Path, string? Header)
{
    public string Source => Path ?? $"header {Header}";

    public static IReadOnlyList<Capture> Parse(string text)
    {
        var captures = new List<Capture>();
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var split = line.IndexOf('=');
            var name = split > 0 ? line[..split].Trim() : "";
            var source = split > 0 ? line[(split + 1)..].Trim() : "";
            if (!RequestVariables.IsName(name) || name == "baseUrl")
                throw new InvalidDataException($"Capture '{line}': start with a variable name other than baseUrl, then =.");
            if (captures.Any(capture => capture.Name == name))
                throw new InvalidDataException($"Duplicate capture '{name}'.");
            if (source.StartsWith("header ", StringComparison.OrdinalIgnoreCase))
                captures.Add(new(name, null, source[7..].Trim()));
            else if (JsonPath.IsSupported(source))
                captures.Add(new(name, source, null));
            else
                throw new InvalidDataException($"Capture '{name}': use a JSON path such as $.id, or header followed by a header name.");
        }
        return captures;
    }

    /// <summary>Returns the captured text, or null when the response does not contain it.</summary>
    public string? Read(string body, IEnumerable<KeyValuePair<string, string>> headers)
    {
        if (Header is not null)
            return headers.Where(pair => pair.Key.Equals(Header, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Value).FirstOrDefault();
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!JsonPath.TryFind(document.RootElement, Path!, out var value) || value.ValueKind == JsonValueKind.Null) return null;
            return value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        }
        catch (JsonException) { return null; }
    }
}
