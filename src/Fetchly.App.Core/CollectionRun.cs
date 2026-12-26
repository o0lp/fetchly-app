using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Fetchly.App.Core;

/// <summary>Rules shared by the desktop and command line for running tests in order.</summary>
public static class CollectionRun
{
    /// <summary>
    /// Rejects configuration errors before anything is sent. Tests that use a value captured by an earlier test
    /// are only checked for undefined variables here; other errors in them are reported when they run.
    /// </summary>
    public static void Preflight(IEnumerable<ApiTest> tests, IReadOnlyDictionary<string, string> variables)
    {
        var captured = new HashSet<string>(StringComparer.Ordinal);
        foreach (var test in tests)
        {
            var rows = DataRows.Parse(test.Data);
            var columns = rows.Count == 0 ? [] : rows[0].Keys.ToHashSet(StringComparer.Ordinal);
            var names = Texts(test).SelectMany(RequestVariables.Names).ToHashSet(StringComparer.Ordinal);
            var missing = names.FirstOrDefault(name => !variables.ContainsKey(name) && !captured.Contains(name) && !columns.Contains(name));
            if (missing is not null) throw new InvalidDataException($"Missing variable '{missing}' in test '{test.Name}'.");
            if (!names.Except(columns).Any(captured.Contains))
                foreach (var row in rows.Count == 0 ? [NoData] : rows)
                    FetchlyTestRunner.ValidateRequest(test, Merge(variables, row));
            foreach (var capture in Capture.Parse(test.Captures)) captured.Add(capture.Name);
        }
    }

    /// <summary>Runs one test and updates the variables with its captures, dropping values it no longer returns.</summary>
    public static async Task<TestResult> RunAsync(ITestRunner runner, ApiTest test, Dictionary<string, string> variables,
        CancellationToken token = default)
    {
        TestResult result;
        for (var attempt = 1; ; attempt++)
        {
            try { result = await runner.RunAsync(test, variables, token) with { Attempts = attempt }; }
            catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException or JsonException or
                IOException or UnauthorizedAccessException)
            {
                // A configuration error stays the same however often it is repeated.
                result = new TestResult(test.Name, null, 0, "", [], ex.Message) { Attempts = attempt };
                break;
            }
            if (result.Passed || attempt > test.Retries) break;
            await Task.Delay(test.RetryDelayMs, token);
        }
        foreach (var capture in Capture.Parse(test.Captures))
            if (result.Captured.TryGetValue(capture.Name, out var value)) variables[capture.Name] = value;
            else variables.Remove(capture.Name);
        return result;
    }

    /// <summary>Runs a test once for each row of its data, or once when it has none. The last row provides the captures.</summary>
    public static async IAsyncEnumerable<TestResult> RunRowsAsync(ITestRunner runner, ApiTest test, Dictionary<string, string> variables,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        var rows = DataRows.Parse(test.Data);
        if (rows.Count == 0)
        {
            yield return await RunAsync(runner, test, variables, token);
            yield break;
        }
        var number = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var values = Merge(variables, row);
            var result = await RunAsync(runner, test, values, token);
            foreach (var capture in Capture.Parse(test.Captures))
                if (values.TryGetValue(capture.Name, out var value) && result.Captured.ContainsKey(capture.Name)) variables[capture.Name] = value;
                else variables.Remove(capture.Name);
            yield return result with { Name = $"{test.Name} [{++number}: {Shorten(string.Join(", ", row.Values))}]" };
        }
    }

    private static readonly IReadOnlyDictionary<string, string> NoData = new Dictionary<string, string>();

    private static Dictionary<string, string> Merge(IReadOnlyDictionary<string, string> variables, IReadOnlyDictionary<string, string> row)
    {
        var values = new Dictionary<string, string>(variables, StringComparer.Ordinal);
        foreach (var pair in row) values[pair.Key] = pair.Value;
        return values;
    }

    private static string Shorten(string text)
    {
        text = text.ReplaceLineEndings(" ");
        return text.Length <= 60 ? text : text[..60] + "...";
    }

    private static IEnumerable<string> Texts(ApiTest test) =>
        new[] { test.Url, test.Headers, test.Body, test.Contains, test.JsonValue }.Concat(test.Auth.Texts()).Concat(test.Checks.Select(check => check.Expected));
}
