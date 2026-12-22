using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fetchly;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.App.Core;

public sealed class FetchlyTestRunner : ITestRunner, IDisposable
{
    private readonly HttpClient httpClient;
    private readonly FetchlyClient client;
    private readonly bool ownsClient;

    public FetchlyTestRunner() : this(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(30),
        MaxResponseContentBufferSize = 5 * 1024 * 1024
    }, true)
    { }

    public FetchlyTestRunner(HttpClient httpClient) : this(httpClient, false) { }

    private FetchlyTestRunner(HttpClient httpClient, bool ownsClient)
    {
        this.httpClient = httpClient;
        this.ownsClient = ownsClient;
        client = new FetchlyClient(httpClient);
    }

    public async Task<TestResult> RunAsync(ApiTest test, IReadOnlyDictionary<string, string> variables,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        test = ExpandExpectations(test, variables);
        using var request = CreateRequest(test, variables);
        var sent = $"{request.Method} {request.RequestUri}";
        try
        {
            using var response = await client.SendAsync(request, token);
            using var scope = TestLogs.BeginScope(TextWriter.Null, new AssertionOptions
            {
                MaxDetailLength = 1000,
                Redact = text => ResultPresentation.Redact(text, variables.Values)
            });
            CheckResult Check(CheckResult outcome, Action assertion)
            {
                var previous = scope.Log.AssertionFailCount;
                assertion();
                return outcome with { Passed = scope.Log.AssertionFailCount == previous };
            }
            var elapsed = response.Elapsed.TotalMilliseconds;
            var checks = new List<CheckResult>
            {
                Check(StatusCheck("HTTP status", test.ExpectedStatus, (int)response.StatusCode),
                    () => ((int)response.StatusCode).IsEqualTo(test.ExpectedStatus, "HTTP status")),
                Check(DurationCheck("Duration", test.MaxDurationMs, elapsed),
                    () => elapsed.IsLessThanOrEqualTo((double)test.MaxDurationMs, "Duration"))
            };
            if (test.Contains.Length > 0)
                checks.Add(Check(new("Response text", false, "Case-sensitive substring match.", test.Contains),
                    () => response.Content.ContainsText(test.Contains, false, "Response text")));
            if (test.JsonPath.Length > 0)
            {
                var json = CheckJson(response.Content, test.JsonPath, test.JsonValue);
                checks.Add(Check(json, () => json.Passed.IsTrue("JSON value")));
            }
            var headers = response.Message.Headers.Concat(response.Message.Content?.Headers.AsEnumerable() ?? [])
                .SelectMany(header => header.Value.Select(value => KeyValuePair.Create(header.Key, value))).ToArray();
            foreach (var check in test.Checks)
            {
                var outcome = EvaluateCheck(check, (int)response.StatusCode, elapsed, response.Content, headers);
                checks.Add(Check(outcome, () => outcome.Passed.IsTrue(check.Name)));
            }
            var captured = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var capture in Capture.Parse(test.Captures))
            {
                var value = capture.Read(response.Content, headers);
                if (value is not null) captured[capture.Name] = value;
                var outcome = new CheckResult($"Capture {capture.Name}", value is not null,
                    $"{capture.Source} was {(value is null ? "missing" : "captured")}.", "present", value ?? "missing", capture.Source);
                checks.Add(Check(outcome, () => outcome.Passed.IsTrue(outcome.Name)));
            }
            return new TestResult(test.Name, (int)response.StatusCode, elapsed, response.Content, checks)
            {
                Request = sent, Size = Encoding.UTF8.GetByteCount(response.Content), Headers = headers, Captured = captured
            };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new TestResult(test.Name, null, 0, "", [], "Request exceeded the HTTP client timeout.") { Request = sent };
        }
        catch (HttpRequestException ex)
        {
            return new TestResult(test.Name, null, 0, "", [], ex.Message) { Request = sent };
        }
    }

    public static void ValidateRequest(ApiTest test, IReadOnlyDictionary<string, string> variables)
    {
        using var request = CreateRequest(ExpandExpectations(test, variables), variables);
    }

    private static ApiTest ExpandExpectations(ApiTest test, IReadOnlyDictionary<string, string> variables)
    {
        string Expand(string text) => RequestVariables.Expand(text, variables);
        return new ApiTest
        {
            Name = test.Name, Method = test.Method, Url = test.Url, Headers = test.Headers, Body = test.Body,
            ExpectedStatus = test.ExpectedStatus, MaxDurationMs = test.MaxDurationMs, Captures = test.Captures,
            Contains = Expand(test.Contains), JsonPath = test.JsonPath, JsonValue = Expand(test.JsonValue),
            Checks = test.Checks.Select(check => new ApiCheck
            {
                Name = check.Name, Kind = check.Kind, Path = check.Path, Expected = Expand(check.Expected)
            }).ToList()
        };
    }

    private static HttpRequestMessage CreateRequest(ApiTest test, IReadOnlyDictionary<string, string> variables)
    {
        ValidateConfiguration(test);
        var uri = OpenApiImporter.RequireHttpUrl(RequestVariables.Expand(test.Url, variables));
        var request = new HttpRequestMessage(new HttpMethod(test.Method), uri);
        try
        {
            var content = RequestVariables.Expand(test.Body, variables);
            if (content.Length > 0)
                request.Content = new StringContent(content, Encoding.UTF8, "application/json");
            foreach (var line in RequestVariables.Expand(test.Headers, variables)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var separator = line.IndexOf(':');
                if (separator <= 0) throw new InvalidDataException("Use one Name: value header per line.");
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Content-Length is calculated automatically.");
                if (key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
                {
                    request.Content ??= new StringContent("");
                    request.Content.Headers.Remove(key);
                    request.Content.Headers.Add(key, value);
                }
                else request.Headers.Add(key, value);
            }
            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    public static void ValidateConfiguration(ApiTest test)
    {
        if (test.ExpectedStatus is < 100 or > 599)
            throw new InvalidDataException("Expected status must be between 100 and 599.");
        if (test.MaxDurationMs is < 1 or > 300000)
            throw new InvalidDataException("Maximum duration must be between 1 and 300000 ms.");
        if (test.JsonPath.Length > 0)
        {
            if (!JsonPath.IsSupported(test.JsonPath))
                throw new InvalidDataException("JSON paths support $.property.child, ['any name'] and [index] segments only.");
            using var expected = JsonDocument.Parse(test.JsonValue);
        }
        foreach (var check in test.Checks)
        {
            if (string.IsNullOrWhiteSpace(check.Name))
                throw new InvalidDataException("Each named check needs a name.");
            if (!ApiCheck.Kinds.Contains(check.Kind))
                throw new InvalidDataException($"Unknown check type: {check.Kind}.");
            if (check.Kind.StartsWith("JSON ", StringComparison.Ordinal) && !JsonPath.IsSupported(check.Path))
                throw new InvalidDataException($"Check '{check.Name}': unsupported JSON path.");
            if (check.Kind == "JSON equals")
            {
                try { using var expected = JsonDocument.Parse(check.Expected); }
                catch (JsonException ex)
                {
                    throw new InvalidDataException($"Check '{check.Name}': expected value must be valid JSON.", ex);
                }
            }
            if (check.Kind == "JSON type" && !new[] { "object", "array", "string", "number", "boolean", "null" }.Contains(check.Expected))
                throw new InvalidDataException($"Check '{check.Name}': expected type must be object, array, string, number, boolean or null.");
            if (check.Kind == "JSON matches") CreatePattern(check);
            if (check.Kind is "JSON at least" or "JSON at most" && !TryNumber(check.Expected, out _))
                throw new InvalidDataException($"Check '{check.Name}': expected value must be a number.");
            if (check.Kind == "JSON length" && !int.TryParse(check.Expected, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                throw new InvalidDataException($"Check '{check.Name}': expected length must be a whole number.");
            if (check.Kind.StartsWith("Header ", StringComparison.Ordinal) && (check.Path.Trim().Length == 0 || check.Path.StartsWith('$')))
                throw new InvalidDataException($"Check '{check.Name}': enter a response header name.");
            if (check.Kind is "JSON contains" or "Header contains" && check.Expected.Length == 0)
                throw new InvalidDataException($"Check '{check.Name}': expected text cannot be empty.");
            if (check.Kind is "HTTP status" or "Maximum duration" &&
                (!int.TryParse(check.Expected, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                 (check.Kind == "HTTP status" ? number is < 100 or > 599 : number is < 1 or > 300000)))
                throw new InvalidDataException($"Check '{check.Name}': invalid numeric expectation.");
            if (check.Kind == "Response contains" && check.Expected.Length == 0)
                throw new InvalidDataException($"Check '{check.Name}': response text cannot be empty.");
        }
        Capture.Parse(test.Captures);
    }

    private static Regex CreatePattern(ApiCheck check)
    {
        try { return new Regex(check.Expected, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"Check '{check.Name}': expected value is not a valid regular expression.", ex);
        }
    }

    private static bool TryNumber(string text, out decimal number) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);

    private static CheckResult StatusCheck(string name, int expected, int received) =>
        new(name, received == expected, $"Expected {expected}; received {received}.", $"{expected}", $"{received}");

    private static CheckResult DurationCheck(string name, int maximum, double elapsed) =>
        new(name, elapsed <= maximum, $"{elapsed:F0} ms / {maximum} ms maximum.", $"at most {maximum} ms", $"{elapsed:F0} ms");

    private static CheckResult EvaluateCheck(ApiCheck check, int status, double elapsed, string content,
        IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        if (check.Kind == "HTTP status")
            return StatusCheck(check.Name, int.Parse(check.Expected, CultureInfo.InvariantCulture), status);
        if (check.Kind == "Maximum duration")
            return DurationCheck(check.Name, int.Parse(check.Expected, CultureInfo.InvariantCulture), elapsed);
        if (check.Kind == "Response contains")
            return new(check.Name, content.Contains(check.Expected, StringComparison.Ordinal),
                $"Expected response to contain: {check.Expected}", check.Expected);
        if (check.Kind.StartsWith("Header ", StringComparison.Ordinal)) return EvaluateHeader(check, headers);
        try
        {
            using var document = JsonDocument.Parse(content);
            var found = JsonPath.TryFind(document.RootElement, check.Path, out var value);
            if (check.Kind == "JSON exists" || check.Kind == "JSON missing")
                return new(check.Name, found == (check.Kind == "JSON exists"),
                    $"Path {check.Path} was {(found ? "present" : "missing")}.",
                    check.Kind == "JSON exists" ? "present" : "missing", found ? "present" : "missing", check.Path);
            if (!found) return new(check.Name, false, $"Path {check.Path} was missing.", check.Expected, "missing", check.Path);
            if (check.Kind == "JSON type")
            {
                var type = value.ValueKind switch
                {
                    JsonValueKind.True or JsonValueKind.False => "boolean",
                    _ => value.ValueKind.ToString().ToLowerInvariant()
                };
                return new(check.Name, type == check.Expected, $"Expected type {check.Expected}; received {type}.",
                    check.Expected, type, check.Path);
            }
            if (check.Kind != "JSON equals") return EvaluateValue(check, value);
            return new(check.Name, JsonNode.DeepEquals(JsonNode.Parse(value.GetRawText()), JsonNode.Parse(check.Expected)),
                $"Expected {check.Expected}; received {value.GetRawText()} at {check.Path}.",
                check.Expected, value.GetRawText(), check.Path);
        }
        catch (JsonException)
        {
            return new(check.Name, false, "Response is not valid JSON.");
        }
    }

    private static CheckResult EvaluateHeader(ApiCheck check, IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        var name = check.Path.Trim();
        var values = headers.Where(header => header.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(header => header.Value).ToArray();
        var passed = check.Kind switch
        {
            "Header equals" => values.Contains(check.Expected, StringComparer.Ordinal),
            "Header contains" => values.Any(value => value.Contains(check.Expected, StringComparison.Ordinal)),
            _ => values.Length > 0
        };
        var received = values.Length == 0 ? "missing" : string.Join(", ", values);
        return new(check.Name, passed, $"Header {name}: {received}.",
            check.Kind == "Header exists" ? "present" : check.Expected, received, $"header {name}");
    }

    private static CheckResult EvaluateValue(ApiCheck check, JsonElement value)
    {
        var raw = value.GetRawText();
        var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : raw;
        CheckResult Outcome(bool passed, string expected, string received) =>
            new(check.Name, passed, $"Expected {expected}; received {received} at {check.Path}.", expected, received, check.Path);
        switch (check.Kind)
        {
            case "JSON contains":
                return Outcome(value.ValueKind switch
                {
                    JsonValueKind.String => text.Contains(check.Expected, StringComparison.Ordinal),
                    JsonValueKind.Array => value.EnumerateArray().Any(item => ItemEquals(item, check.Expected)),
                    _ => false
                }, $"contains {check.Expected}", raw);
            case "JSON matches":
                try { return Outcome(CreatePattern(check).IsMatch(text), $"matches {check.Expected}", raw); }
                catch (RegexMatchTimeoutException) { return new(check.Name, false, "The regular expression took too long to evaluate."); }
            case "JSON length":
                int? length = value.ValueKind switch
                {
                    JsonValueKind.Array => value.GetArrayLength(),
                    JsonValueKind.String => text.Length,
                    JsonValueKind.Object => value.EnumerateObject().Count(),
                    _ => null
                };
                return Outcome(length == int.Parse(check.Expected, CultureInfo.InvariantCulture),
                    $"length {check.Expected}", length is null ? "a value without a length" : $"length {length}");
            default:
                TryNumber(check.Expected, out var limit);
                var passed = value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) &&
                    (check.Kind == "JSON at least" ? number >= limit : number <= limit);
                return Outcome(passed, $"{check.Kind["JSON ".Length..]} {check.Expected}", raw);
        }
    }

    /// <summary>An array item matches as text, or as JSON when the expectation is valid JSON.</summary>
    private static bool ItemEquals(JsonElement item, string expected)
    {
        if (item.ValueKind == JsonValueKind.String && item.GetString() == expected) return true;
        try { return JsonNode.DeepEquals(JsonNode.Parse(item.GetRawText()), JsonNode.Parse(expected)); }
        catch (JsonException) { return false; }
    }

    private static CheckResult CheckJson(string content, string path, string expected)
    {
        return EvaluateCheck(new ApiCheck { Name = "JSON value", Kind = "JSON equals", Path = path, Expected = expected },
            0, 0, content, []);
    }

    public void Dispose()
    {
        if (ownsClient) httpClient.Dispose();
    }
}
