using System.Text.RegularExpressions;

namespace Fetchly.App.Core;

public static partial class RequestVariables
{
    [GeneratedRegex(@"\{\{([A-Za-z_][A-Za-z0-9_]*)\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex VariableName();

    public static string Expand(string text, IReadOnlyDictionary<string, string> variables) =>
        Placeholder().Replace(text, match => variables.TryGetValue(match.Groups[1].Value, out var value)
            ? value : throw new InvalidDataException($"Missing variable '{match.Groups[1].Value}'."));

    public static Dictionary<string, string> ParseLines(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var split = line.IndexOf('=');
            if (split <= 0) throw new InvalidDataException("Use one name=value pair per line.");
            var name = line[..split].Trim();
            if (!VariableName().IsMatch(name))
                throw new InvalidDataException($"Invalid variable name '{name}'. Use letters, digits and underscores; start with a letter or underscore.");
            if (!values.TryAdd(name, line[(split + 1)..].Trim()))
                throw new InvalidDataException($"Duplicate variable '{name}'.");
        }
        return values;
    }
}
