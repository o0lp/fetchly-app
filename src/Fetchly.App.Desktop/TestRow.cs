using System.ComponentModel;
using System.Runtime.CompilerServices;
using Fetchly.App.Core;

namespace Fetchly.App.Desktop;

internal enum RunState { NotRun, Running, Passed, Failed }

/// <summary>A sidebar entry: a saved test plus its session-only run state.</summary>
internal sealed class TestRow(ApiTest test) : INotifyPropertyChanged
{
    private RunState state;
    public event PropertyChangedEventHandler? PropertyChanged;

    public ApiTest Test { get; } = test;
    public string Method => Test.Method;

    /// <summary>The name without a leading method, which the row already shows.</summary>
    public string Title => Test.Name.StartsWith(Method + " ", StringComparison.Ordinal) ? Test.Name[(Method.Length + 1)..] : Test.Name;

    /// <summary>The result to show. A test with data has one for each row, of which the first failure is shown.</summary>
    public TestResult? Result { get; private set; }

    /// <summary>All results of the latest run, one for each row of data.</summary>
    public IReadOnlyList<TestResult> Results { get; private set; } = [];

    /// <summary>True once the test was edited after producing <see cref="Result"/>.</summary>
    public bool Stale { get; set; }

    public RunState State
    {
        get => state;
        private set
        {
            state = value;
            Notify();
            Notify(nameof(StateText));
        }
    }

    /// <summary>True when collection runs leave the test out.</summary>
    public bool IsOff => !Test.Enabled;

    public string StateText => State switch
    {
        RunState.NotRun when IsOff => "Skipped in collection runs",
        RunState.Running => "Running",
        RunState.Passed => "Passed",
        RunState.Failed => "Failed",
        _ => "Not run"
    };

    public void Reset() => Set([], RunState.NotRun);
    public void Start() => Set([], RunState.Running);
    public void Complete(IReadOnlyList<TestResult> results) =>
        Set(results, results.Count > 0 && results.All(result => result.Passed) ? RunState.Passed : RunState.Failed);

    public void Select(int index) => Result = Results[index];

    public int BodyLength => Results.Sum(result => result.Body.Length);
    public void DropBodies(string notice)
    {
        var index = Result is null ? -1 : Results.ToList().IndexOf(Result);
        Results = Results.Select(result => result with { Body = notice }).ToArray();
        if (index >= 0) Result = Results[index];
    }
    public void DetailsChanged()
    {
        Notify(nameof(Method));
        Notify(nameof(Title));
        Notify(nameof(IsOff));
        Notify(nameof(StateText));
    }

    private void Set(IReadOnlyList<TestResult> results, RunState next)
    {
        Results = results;
        Result = results.FirstOrDefault(result => !result.Passed) ?? results.FirstOrDefault();
        Stale = false;
        State = next;
    }

    private void Notify([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}
