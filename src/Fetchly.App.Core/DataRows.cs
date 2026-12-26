using System.Text;

namespace Fetchly.App.Core;

/// <summary>Reads the data table of a test: comma-separated values with variable names in the first row.</summary>
public static class DataRows
{
    public const int MaximumRows = 1000;

    public static IReadOnlyList<IReadOnlyDictionary<string, string>> Parse(string text)
    {
        var lines = Read(text);
        if (lines.Count == 0) return [];
        var names = lines[0].Select(name => name.Trim()).ToArray();
        foreach (var name in names)
            if (!RequestVariables.IsName(name) || name == "baseUrl")
                throw new InvalidDataException($"Data column '{name}': use a variable name other than baseUrl.");
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new InvalidDataException("Data columns need unique names.");
        // A header alone would otherwise look like a test that ran.
        if (lines.Count == 1) throw new InvalidDataException("Add at least one row of data below the column names.");
        if (lines.Count - 1 > MaximumRows) throw new InvalidDataException($"Data is limited to {MaximumRows} rows.");
        return lines.Skip(1).Select((values, index) =>
        {
            if (values.Count != names.Length)
                throw new InvalidDataException($"Data row {index + 1} has {values.Count} values for {names.Length} columns.");
            return (IReadOnlyDictionary<string, string>)names.Zip(values).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.Ordinal);
        }).ToArray();
    }

    private static List<List<string>> Read(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var value = new StringBuilder();
        bool quoted = false, wasQuoted = false;
        void EndValue()
        {
            row.Add(wasQuoted ? value.ToString() : value.ToString().Trim());
            value.Clear();
            wasQuoted = false;
        }
        void EndRow()
        {
            var blank = row.Count == 0 && !wasQuoted && string.IsNullOrWhiteSpace(value.ToString());
            if (!blank) { EndValue(); rows.Add(row); row = []; }
            value.Clear();
        }
        text = text.Replace("\r\n", "\n");
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character != '"') value.Append(character);
                else if (index + 1 < text.Length && text[index + 1] == '"') { value.Append('"'); index++; }
                else quoted = false;
            }
            else if (character == '"' && !wasQuoted && string.IsNullOrWhiteSpace(value.ToString())) { value.Clear(); quoted = wasQuoted = true; }
            else if (character == ',') EndValue();
            else if (character == '\n') EndRow();
            else if (!wasQuoted) value.Append(character);
            else if (!char.IsWhiteSpace(character)) throw new InvalidDataException("Data has text after a closing quote.");
        }
        if (quoted) throw new InvalidDataException("Data has an unclosed quote.");
        EndRow();
        return rows;
    }
}
