using System.Globalization;
using System.Text.RegularExpressions;

namespace Fetchly.App.Core;

public static partial class RequestVariables
{
    [GeneratedRegex(@"\{\{(\$?[A-Za-z_][A-Za-z0-9_]*)\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex VariableName();

    public static string Expand(string text, IReadOnlyDictionary<string, string> variables) =>
        Placeholder().Replace(text, match => Find(match.Groups[1].Value, variables)
            ?? throw new InvalidDataException(match.Groups[1].Value.StartsWith('$')
                ? $"Unknown generated value '{match.Groups[1].Value}'. Use $guid, $timestamp, $isoTimestamp or $randomInt."
                : $"Missing variable '{match.Groups[1].Value}'."));

    /// <summary>Expands declared variables and leaves every other placeholder in place.</summary>
    public static string ExpandKnown(string text, IReadOnlyDictionary<string, string> variables) =>
        Placeholder().Replace(text, match => variables.GetValueOrDefault(match.Groups[1].Value) ?? match.Value);

    /// <summary>Reads FETCHLY_VAR_name process variables, keyed by name.</summary>
    public static Dictionary<string, string> FromProcess()
    {
        const string prefix = "FETCHLY_VAR_";
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            if (entry.Key is string key && key.StartsWith(prefix, StringComparison.Ordinal) && entry.Value is string value)
                values[key[prefix.Length..]] = value;
        return values;
    }

    /// <summary>Lists the variables a text refers to, excluding generated values.</summary>
    public static IEnumerable<string> Names(string text) => Placeholder().Matches(text)
        .Select(match => match.Groups[1].Value).Where(name => !name.StartsWith('$'));

    public static bool IsName(string text) => VariableName().IsMatch(text);

    private static string? Find(string name, IReadOnlyDictionary<string, string> variables) => name switch
    {
        "$guid" => Guid.NewGuid().ToString(),
        "$timestamp" => DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        "$isoTimestamp" => DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
        "$randomInt" => Random.Shared.Next(0, 1000).ToString(CultureInfo.InvariantCulture),
        _ => variables.GetValueOrDefault(name)
    };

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
