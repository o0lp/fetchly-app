using System.ComponentModel;

namespace Fetchly.App.Core;

public sealed class ApiProject
{
    public int FormatVersion { get; set; } = 1;
    public string Name { get; set; } = "Untitled workspace";
    public string BaseUrl { get; set; } = "https://api.example.com";
    public List<ApiOperation> Operations { get; set; } = [];
    public List<ApiTest> Tests { get; set; } = [];
    public Dictionary<string, string> Variables { get; set; } = [];
}

public sealed class ApiOperation
{
    public string Method { get; set; } = "GET";
    public string Path { get; set; } = "/";
    public string Summary { get; set; } = "";
    public string Tag { get; set; } = "API";
    public string Body { get; set; } = "";
    public int ExpectedStatus { get; set; } = 200;
    public List<string> Parameters { get; set; } = [];
    public override string ToString() => $"{Method,-7} {Path}  {Summary}";
}

public sealed class ApiTest : INotifyPropertyChanged
{
    private string name = "New test";
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name
    {
        get => name;
        set
        {
            if (name == value) return;
            name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }
    public string Method { get; set; } = "GET";
    public string Url { get; set; } = "{{baseUrl}}/";
    public string Headers { get; set; } = "";
    public string Body { get; set; } = "";
    public int ExpectedStatus { get; set; } = 200;
    public string Contains { get; set; } = "";
    public string JsonPath { get; set; } = "";
    public string JsonValue { get; set; } = "";
    public int MaxDurationMs { get; set; } = 5000;
    public override string ToString() => Name;
}

public sealed record CheckResult(string Name, bool Passed, string Detail);
public sealed record TestResult(string Name, int? StatusCode, double DurationMs,
    string Body, IReadOnlyList<CheckResult> Checks, string? Error = null)
{
    public bool Passed => Error is null && Checks.All(check => check.Passed);
}
