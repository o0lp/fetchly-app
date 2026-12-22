using System.Text.Json;
using System.Text.RegularExpressions;

namespace Fetchly.App.Core;

/// <summary>The supported path subset: $, .name, ['any name'] and [index].</summary>
public static partial class JsonPath
{
    [GeneratedRegex(@"^\$(?:\.[A-Za-z_][A-Za-z0-9_-]*|\['[^'\r\n]+'\]|\[[0-9]+\])*$")]
    private static partial Regex Supported();

    [GeneratedRegex(@"\.([A-Za-z_][A-Za-z0-9_-]*)|\['([^']+)'\]|\[([0-9]+)\]")]
    private static partial Regex Segments();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_-]*$")]
    private static partial Regex SimpleName();

    public static bool IsSupported(string path) => Supported().IsMatch(path);

    public static string Child(string path, string name) => SimpleName().IsMatch(name) ? $"{path}.{name}" : $"{path}['{name}']";

    public static bool TryFind(JsonElement root, string path, out JsonElement value)
    {
        value = root;
        foreach (Match segment in Segments().Matches(path))
        {
            if (segment.Groups[3].Success)
            {
                if (value.ValueKind != JsonValueKind.Array ||
                    !int.TryParse(segment.Groups[3].Value, out var index) || index >= value.GetArrayLength()) return false;
                value = value[index];
                continue;
            }
            var name = segment.Groups[1].Success ? segment.Groups[1].Value : segment.Groups[2].Value;
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out value)) return false;
        }
        return true;
    }
}
