using System.Collections.ObjectModel;

namespace Fetchly.App.Core;

/// <summary>Runs named tests from a saved Fetchly project in a .NET test or UI automation scenario.</summary>
public sealed class FetchlyScenario : IDisposable
{
    private readonly ApiTest[] tests;
    private readonly ITestRunner runner;
    private readonly IDisposable? ownedRunner;
    private readonly Dictionary<string, string> variables;
    private readonly string[] secrets;
    private bool disposed;

    private FetchlyScenario(ApiProject project, ITestRunner runner, IDisposable? ownedRunner,
        IReadOnlyDictionary<string, string>? variableOverrides)
    {
        this.runner = runner;
        this.ownedRunner = ownedRunner;
        tests = project.Tests.ToArray();
        variables = project.GetVariables(null);

        var processVariables = RequestVariables.FromProcess();
        processVariables.Remove("baseUrl");
        foreach (var pair in processVariables) variables[pair.Key] = pair.Value;
        if (variableOverrides is not null)
        {
            foreach (var pair in variableOverrides) variables[pair.Key] = pair.Value;
        }
        secrets = processVariables.Values
            .Concat(variableOverrides?.Values ?? [])
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The names of tests available in the saved project.</summary>
    public IReadOnlyList<string> TestNames
    {
        get { ThrowIfDisposed(); return tests.Select(test => test.Name).ToArray(); }
    }

    /// <summary>A snapshot of resolved and captured variables for use in the calling test.</summary>
    public IReadOnlyDictionary<string, string> Variables
    {
        get { ThrowIfDisposed(); return new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(variables, StringComparer.Ordinal)); }
    }

    /// <summary>Loads a Fetchly project using the real HTTP runner.</summary>
    public static Task<FetchlyScenario> LoadAsync(string projectPath, string? environmentName = null,
        IReadOnlyDictionary<string, string>? variableOverrides = null, CancellationToken cancellationToken = default) =>
        LoadCoreAsync(projectPath, null, environmentName, variableOverrides, cancellationToken);

    /// <summary>Loads a project with a caller-provided runner, primarily for isolated tests.</summary>
    public static Task<FetchlyScenario> LoadAsync(string projectPath, ITestRunner runner, string? environmentName = null,
        IReadOnlyDictionary<string, string>? variableOverrides = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return LoadCoreAsync(projectPath, runner, environmentName, variableOverrides, cancellationToken);
    }

    private static async Task<FetchlyScenario> LoadCoreAsync(string projectPath, ITestRunner? runner,
        string? environmentName, IReadOnlyDictionary<string, string>? variableOverrides, CancellationToken cancellationToken)
    {
        if (variableOverrides?.ContainsKey("baseUrl") == true)
            throw new ArgumentException("Set baseUrl in the selected Fetchly environment, not as a variable override.",
                nameof(variableOverrides));
        var project = await ProjectStore.LoadAsync(projectPath, cancellationToken);
        ApiEnvironment? environment = null;
        if (!string.IsNullOrWhiteSpace(environmentName) &&
            !environmentName.Equals(ApiEnvironment.DefaultName, StringComparison.OrdinalIgnoreCase))
        {
            environment = project.Environments.FirstOrDefault(item =>
                item.Name.Equals(environmentName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException($"Environment '{environmentName}' is not in the project.");
        }
        project.BaseUrl = (environment?.BaseUrl ?? project.BaseUrl).TrimEnd('/');
        if (environment is not null)
        {
            foreach (var pair in environment.Variables) project.Variables[pair.Key] = pair.Value;
        }
        var actualRunner = runner ?? new FetchlyTestRunner();
        return new FetchlyScenario(project, actualRunner, runner is null ? (IDisposable)actualRunner : null, variableOverrides);
    }

    /// <summary>Runs one uniquely named project test and makes its captured values available to later calls.</summary>
    public async Task<TestResult> RunAsync(string testName, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var matches = tests.Where(test => test.Name.Equals(testName, StringComparison.Ordinal)).ToArray();
        if (matches.Length == 0) throw new KeyNotFoundException($"Test '{testName}' was not found in the Fetchly project.");
        if (matches.Length > 1) throw new InvalidDataException($"Test name '{testName}' is ambiguous; give tests unique names.");

        CollectionRun.Preflight(matches, variables);
        var result = await CollectionRun.RunAsync(runner, matches[0], variables, cancellationToken);
        return ResultPresentation.Prepare(result, secrets);
    }

    /// <summary>Gets a resolved or captured variable. Captured values are returned unredacted for test setup.</summary>
    public string GetVariable(string name)
    {
        ThrowIfDisposed();
        return variables.TryGetValue(name, out var value)
            ? value
            : throw new KeyNotFoundException($"Variable '{name}' is not available. Run its capturing test first.");
    }

    public void Dispose()
    {
        if (disposed) return;
        ownedRunner?.Dispose();
        disposed = true;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
    }
}
