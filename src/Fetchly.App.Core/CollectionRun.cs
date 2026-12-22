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
            var names = Texts(test).SelectMany(RequestVariables.Names).ToHashSet(StringComparer.Ordinal);
            var missing = names.FirstOrDefault(name => !variables.ContainsKey(name) && !captured.Contains(name));
            if (missing is not null) throw new InvalidDataException($"Missing variable '{missing}' in test '{test.Name}'.");
            if (!names.Overlaps(captured)) FetchlyTestRunner.ValidateRequest(test, variables);
            foreach (var capture in Capture.Parse(test.Captures)) captured.Add(capture.Name);
        }
    }

    /// <summary>Runs one test and updates the variables with its captures, dropping values it no longer returns.</summary>
    public static async Task<TestResult> RunAsync(ITestRunner runner, ApiTest test, Dictionary<string, string> variables,
        CancellationToken token = default)
    {
        TestResult result;
        try { result = await runner.RunAsync(test, variables, token); }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException or JsonException)
        {
            result = new TestResult(test.Name, null, 0, "", [], ex.Message);
        }
        foreach (var capture in Capture.Parse(test.Captures))
            if (result.Captured.TryGetValue(capture.Name, out var value)) variables[capture.Name] = value;
            else variables.Remove(capture.Name);
        return result;
    }

    private static IEnumerable<string> Texts(ApiTest test) =>
        new[] { test.Url, test.Headers, test.Body, test.Contains, test.JsonValue }.Concat(test.Checks.Select(check => check.Expected));
}
