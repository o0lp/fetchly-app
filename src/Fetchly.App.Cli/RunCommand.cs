using System.Text.Json;
using Fetchly.App.Core;

namespace Fetchly.App.Cli;

/// <summary>Runs a saved project without a window. Exit codes: 0 passed, 1 tests failed, 2 could not run.</summary>
public static class RunCommand
{
    private const string Usage = """
        Usage: Fetchly.App.Cli <project.fetchly.json> [options]

          --env <name>      Environment to use (default: Default)
          --junit <path>    Write a JUnit XML report
          --bail            Stop after the first failed test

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
            string? path = null, environmentName = null, junit = null;
            var bail = false;
            for (var index = 0; index < args.Length; index++)
            {
                string Value() => index + 1 < args.Length ? args[++index] : throw new InvalidDataException($"{args[index]} needs a value.");
                switch (args[index])
                {
                    case "--env": environmentName = Value(); break;
                    case "--junit": junit = Value(); break;
                    case "--bail": bail = true; break;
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
            CollectionRun.Preflight(project.Tests, variables);

            var results = new List<TestResult>();
            foreach (var test in project.Tests)
            {
                var result = ResultPresentation.Prepare(await CollectionRun.RunAsync(runner, test, variables, token), process.Values);
                results.Add(result);
                await output.WriteLineAsync($"{(result.Passed ? "PASS" : "FAIL")}  {result.Name}  {result.StatusCode}  {result.DurationMs:F0} ms");
                foreach (var check in result.Checks.Where(check => !check.Passed))
                    await output.WriteLineAsync($"      {check.Name}: {check.Detail}");
                if (result.Error is not null) await output.WriteLineAsync($"      {result.Error}");
                if (bail && !result.Passed) break;
            }
            var passed = results.Count(result => result.Passed);
            await output.WriteLineAsync($"\n{passed} passed, {results.Count - passed} failed, {project.Tests.Count - results.Count} not run.");
            if (junit is not null)
                await File.WriteAllTextAsync(junit, JUnitReport.Create(project.Name, results).ToString(), token);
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
}
