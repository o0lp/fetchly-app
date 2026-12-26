using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fetchly.App.Core;

public sealed class ApiProject
{
    public const int CurrentFormat = 4;
    public int FormatVersion { get; set; } = CurrentFormat;
    public string Name { get; set; } = "Untitled workspace";
    public string BaseUrl { get; set; } = "https://api.example.com";
    public List<ApiOperation> Operations { get; set; } = [];
    public List<ApiTest> Tests { get; set; } = [];
    public Dictionary<string, string> Variables { get; set; } = [];

    /// <summary>Alternatives to the default base URL and variables above.</summary>
    public List<ApiEnvironment> Environments { get; set; } = [];

    /// <summary>The sign-in of every test that does not set its own.</summary>
    public ApiAuth Auth { get; set; } = new();

    /// <summary>The folder of the project file, where uploaded files are found. Null until the project is saved.</summary>
    [JsonIgnore]
    public string? Folder { get; set; }

    /// <summary>What an import could not take over, for the person who imported it.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ImportNotes { get; set; } = [];

    /// <summary>Returns a copy of a test that no longer depends on the project, ready to run.</summary>
    public ApiTest Resolve(ApiTest test)
    {
        var copy = JsonSerializer.Deserialize<ApiTest>(JsonSerializer.Serialize(test))!;
        copy.Folder = Folder;
        // A test can replace the workspace sign-in with a header of its own.
        if (copy.Auth.Kind == ApiAuth.Inherit) copy.Auth = copy.HasHeader("Authorization") ? new() : Auth;
        return copy;
    }

    /// <summary>Merges the default variables with those of an environment. Null selects the defaults only.</summary>
    public Dictionary<string, string> GetVariables(ApiEnvironment? environment)
    {
        var values = new Dictionary<string, string>(Variables, StringComparer.Ordinal);
        foreach (var pair in environment?.Variables ?? []) values[pair.Key] = pair.Value;
        values["baseUrl"] = (environment?.BaseUrl ?? BaseUrl).TrimEnd('/');
        return values;
    }
}

public sealed class ApiEnvironment
{
    public const string DefaultName = "Default";
    public string Name { get; set; } = "";
    public string BaseUrl { get; set; } = "https://api.example.com";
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

    /// <summary>One of <see cref="RequestBody.Kinds"/>.</summary>
    public string BodyKind { get; set; } = RequestBody.Raw;

    /// <summary>The JSON schema of the expected response, or empty when the definition has none that can be checked.</summary>
    public string ResponseSchema { get; set; } = "";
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

    /// <summary>One of <see cref="RequestBody.Kinds"/>. Forms use one name=value field per line.</summary>
    public string BodyKind { get; set; } = RequestBody.Raw;
    public ApiAuth Auth { get; set; } = new() { Kind = ApiAuth.Inherit };

    /// <summary>False leaves the test out of collection runs. It is reported as skipped.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Labels for choosing tests, separated by commas or spaces.</summary>
    public string Tags { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>How often to repeat a test that fails, for systems that need time to become consistent.</summary>
    public int Retries { get; set; }
    public int RetryDelayMs { get; set; } = 1000;

    /// <summary>Comma-separated values with variable names in the first row. The test runs once for each further row.</summary>
    public string Data { get; set; } = "";

    /// <summary>The folder of the project, set by <see cref="ApiProject.Resolve"/>.</summary>
    [JsonIgnore]
    public string? Folder { get; set; }

    [JsonIgnore]
    public IReadOnlyList<string> TagList => Tags.Split([',', ' ', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    internal bool HasHeader(string name) => Headers.Split('\n').Any(line =>
        line.IndexOf(':') is > 0 and var split && line[..split].Trim().Equals(name, StringComparison.OrdinalIgnoreCase));

    public int ExpectedStatus { get; set; } = 200;
    public string Contains { get; set; } = "";
    public string JsonPath { get; set; } = "";
    public string JsonValue { get; set; } = "";
    public int MaxDurationMs { get; set; } = 5000;
    public List<ApiCheck> Checks { get; set; } = [];

    /// <summary>Values to keep for later tests, one "name = $.json.path" or "name = header Name" per line.</summary>
    public string Captures { get; set; } = "";
    public override string ToString() => Name;
}

public sealed class ApiCheck : INotifyPropertyChanged
{
    private string name = "New check";
    private string kind = "JSON equals";
    public event PropertyChangedEventHandler? PropertyChanged;
    public static readonly string[] Kinds =
    [
        "HTTP status", "Maximum duration", "Response contains",
        "JSON equals", "JSON exists", "JSON missing", "JSON type",
        "JSON contains", "JSON matches", "JSON at least", "JSON at most", "JSON length",
        "Header equals", "Header contains", "Header exists", "JSON schema"
    ];

    public string Name
    {
        get => name;
        set { if (name != value) { name = value; PropertyChanged?.Invoke(this, new(nameof(Name))); } }
    }
    public string Kind
    {
        get => kind;
        set { if (kind != value) { kind = value; PropertyChanged?.Invoke(this, new(nameof(Kind))); } }
    }
    /// <summary>A JSON path for JSON checks, or a header name for header checks.</summary>
    public string Path { get; set; } = "$";
    public string Expected { get; set; } = "";
    public override string ToString() => $"{Name} ({Kind})";
}

public sealed record CheckResult(string Name, bool Passed, string Detail,
    string? Expected = null, string? Received = null, string? Path = null);
public sealed record TestResult(string Name, int? StatusCode, double DurationMs,
    string Body, IReadOnlyList<CheckResult> Checks, string? Error = null)
{
    public bool Passed => Error is null && Checks.All(check => check.Passed);

    /// <summary>The method and resolved URL that were sent.</summary>
    public string Request { get; init; } = "";
    public long Size { get; init; }
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];
    public IReadOnlyDictionary<string, string> Captured { get; init; } = new Dictionary<string, string>();

    /// <summary>How often the request was sent. More than one means that earlier attempts failed.</summary>
    public int Attempts { get; init; } = 1;

    /// <summary>Sign-in values that <see cref="ResultPresentation.Prepare"/> masks.</summary>
    internal IReadOnlyList<string> Secrets { get; init; } = [];
}
