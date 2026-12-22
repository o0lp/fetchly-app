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
    public TestResult? Result { get; private set; }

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

    public string StateText => State switch
    {
        RunState.Running => "Running",
        RunState.Passed => "Passed",
        RunState.Failed => "Failed",
        _ => "Not run"
    };

    public void Reset() => Set(null, RunState.NotRun);
    public void Start() => Set(null, RunState.Running);
    public void Complete(TestResult result) => Set(result, result.Passed ? RunState.Passed : RunState.Failed);
    public void DropBody(string notice)
    {
        if (Result is not null) Result = Result with { Body = notice };
    }
    public void DetailsChanged()
    {
        Notify(nameof(Method));
        Notify(nameof(Title));
    }

    private void Set(TestResult? result, RunState next)
    {
        Result = result;
        Stale = false;
        State = next;
    }

    private void Notify([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}
