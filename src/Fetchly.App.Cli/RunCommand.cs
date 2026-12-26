using System.Text.Json;
using Fetchly.App.Core;

namespace Fetchly.App.Cli;

/// <summary>Runs a saved project without a window. Exit codes: 0 passed, 1 tests failed, 2 could not run.</summary>
public static class RunCommand
{
    private const string Usage = """
        Usage: fetchly <project.fetchly.json> [options]

          --env <name>        Environment to use (default: Default)
          --var <name=value>  Set a variable; repeat for more. Use FETCHLY_VAR_name for secrets
          --tag <tag>         Run only tests with this tag; repeat to add more tags
          --test <name>       Run only the test with this name; repeat to add more tests
          --junit <path>      Write a JUnit XML report
          --html <path>       Write an HTML report
          --bail              Stop after the first failed test
          --list              Show the selected tests without sending anything

        Set variables and secrets with FETCHLY_VAR_name; their values are masked in output.
        Exit codes: 0 all passed, 1 a test failed, 2 the run could not start or was cancelled.
        """;

    public static async Task<int> ExecuteAsync(string[] args, ITestRunner runner, TextWriter output, TextWriter error,
        CancellationToken token = default)
    {
        if (args.Contains("--help") || args.Contains("-h"))
        {
            await output.WriteLineAsync(Usage);
            return 0;
        }
        var process = RequestVariables.FromProcess();
        try
        {
            string? path = null, environmentName = null, junit = null, html = null;
            bool bail = false, list = false;
            var tags = new List<string>();
            var names = new List<string>();
            var given = new List<string>();
            for (var index = 0; index < args.Length; index++)
            {
                string Value() => index + 1 < args.Length ? args[++index] : throw new InvalidDataException($"{args[index]} needs a value.");
                switch (args[index])
                {
                    case "--env": environmentName = Value(); break;
                    case "--var": given.Add(Value()); break;
                    case "--tag": tags.Add(Value()); break;
                    case "--test": names.Add(Value()); break;
                    case "--junit": junit = Value(); break;
                    case "--html": html = Value(); break;
                    case "--bail": bail = true; break;
                    case "--list": list = true; break;
                    case var value when !value.StartsWith('-') && path is null: path = value; break;
                    case var value: throw new InvalidDataException($"Unexpected argument '{value}'.\n\n{Usage}");
                }
            }
            if (path is null) throw new InvalidDataException(Usage);

            var project = await ProjectStore.LoadAsync(path, token);
            if (project.Tests.Count == 0) throw new InvalidDataException("The project has no tests.");
            ApiEnvironment? environment = null;
            if (environmentName is not null && !environmentName.Equals(ApiEnvironment.DefaultName, StringComparison.OrdinalIgnoreCase))
                environment = project.Environments.FirstOrDefault(item => item.Name.Equals(environmentName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException($"Environment '{environmentName}' is not in the project.");
            var variables = project.GetVariables(environment);
            foreach (var pair in process.Where(pair => pair.Key != "baseUrl")) variables[pair.Key] = pair.Value;
            foreach (var pair in RequestVariables.ParseLines(string.Join('\n', given)))
                variables[pair.Key] = pair.Key == "baseUrl" ? pair.Value.TrimEnd('/') : pair.Value;

            var selected = Select(project, tags, names);
            var tests = selected.Where(test => test.Enabled).Select(project.Resolve).ToArray();
            var skipped = selected.Where(test => !test.Enabled).Select(test => test.Name).ToArray();
            if (list)
            {
                foreach (var test in selected)
                    await output.WriteLineAsync($"{(test.Enabled ? "" : "(skipped) ")}{test.Name}{(test.TagList.Count > 0 ? $"  [{string.Join(", ", test.TagList)}]" : "")}");
                return 0;
            }
            if (tests.Length == 0) throw new InvalidDataException("Every selected test is switched off.");
            CollectionRun.Preflight(tests, variables);

            var started = DateTimeOffset.Now;
            var results = new List<TestResult>();
            var finished = 0;
            foreach (var test in tests)
            {
                await foreach (var row in CollectionRun.RunRowsAsync(runner, test, variables, token))
                {
                    var result = ResultPresentation.Prepare(row, process.Values);
                    results.Add(result);
                    await output.WriteLineAsync($"{(result.Passed ? "PASS" : "FAIL")}  {result.Name}  {result.StatusCode}  {result.DurationMs:F0} ms" +
                        (result.Attempts > 1 ? $"  (sent {result.Attempts} times)" : ""));
                    foreach (var check in result.Checks.Where(check => !check.Passed))
                        await output.WriteLineAsync($"      {check.Name}: {check.Detail.ReplaceLineEndings("\n        ")}");
                    if (result.Error is not null) await output.WriteLineAsync($"      {result.Error}");
                    if (bail && !result.Passed) break;
                }
                finished++;
                if (bail && !results[^1].Passed) break;
            }
            var passed = results.Count(result => result.Passed);
            var notRun = tests.Length - finished;
            await output.WriteLineAsync($"\n{passed} passed, {results.Count - passed} failed, {notRun} not run." +
                (skipped.Length > 0 ? $" {skipped.Length} skipped." : ""));
            if (junit is not null)
                await File.WriteAllTextAsync(junit, JUnitReport.Create(project.Name, results, skipped).ToString(), token);
            if (html is not null)
                await File.WriteAllTextAsync(html, HtmlReport.Create(project.Name, environment?.Name ?? ApiEnvironment.DefaultName,
                    started, results, skipped, notRun), token);
            return passed == results.Count ? 0 : 1;
        }
        catch (OperationCanceledException)
        {
            await error.WriteLineAsync("Cancelled.");
            return 2;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
            FormatException or ArgumentException or InvalidOperationException)
        {
            await error.WriteLineAsync(ResultPresentation.Redact(ex.Message, process.Values));
            return 2;
        }
    }

    /// <summary>Applies the filters. A filter that matches nothing is an error, so a typo cannot pass a build.</summary>
    private static List<ApiTest> Select(ApiProject project, List<string> tags, List<string> names)
    {
        foreach (var name in names.Where(name => project.Tests.All(test => test.Name != name)))
            throw new InvalidDataException($"Test '{name}' is not in the project.");
        foreach (var tag in tags.Where(tag => !project.Tests.Any(test => test.TagList.Contains(tag, StringComparer.OrdinalIgnoreCase))))
            throw new InvalidDataException($"No test has the tag '{tag}'.");
        return project.Tests.Where(test => names.Count == 0 && tags.Count == 0 || names.Contains(test.Name) ||
            test.TagList.Any(tag => tags.Contains(tag, StringComparer.OrdinalIgnoreCase))).ToList();
    }
}
