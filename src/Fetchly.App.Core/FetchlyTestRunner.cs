using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fetchly;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.App.Core;

public sealed partial class FetchlyTestRunner : ITestRunner, IDisposable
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

    [GeneratedRegex(@"^\$(?:\.[A-Za-z_][A-Za-z0-9_-]*|\[[0-9]+\])*$")]
    private static partial Regex SupportedPath();

    [GeneratedRegex(@"\.([A-Za-z_][A-Za-z0-9_-]*)|\[([0-9]+)\]")]
    private static partial Regex PathSegments();

    public async Task<TestResult> RunAsync(ApiTest test, IReadOnlyDictionary<string, string> variables,
        CancellationToken token = default)
    {
        if (test.ExpectedStatus is < 100 or > 599)
            throw new InvalidDataException("Expected status must be between 100 and 599.");
        if (test.MaxDurationMs is < 1 or > 300000)
            throw new InvalidDataException("Maximum duration must be between 1 and 300000 ms.");
        if (test.JsonPath.Length > 0)
        {
            if (!SupportedPath().IsMatch(test.JsonPath))
                throw new InvalidDataException("JSON paths support $.property.child and [index] segments only.");
            using var expected = JsonDocument.Parse(test.JsonValue);
        }
        var uri = OpenApiImporter.RequireHttpUrl(RequestVariables.Expand(test.Url, variables));
        using var request = new HttpRequestMessage(new HttpMethod(test.Method), uri);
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
        try
        {
            using var response = await client.SendAsync(request, token);
            using var scope = TestLogs.BeginScope(TextWriter.Null, new AssertionOptions
            {
                MaxDetailLength = 1000,
                Redact = text => ResultPresentation.Redact(text, variables.Values)
            });
            CheckResult Check(string name, string detail, Action assertion)
            {
                var previous = scope.Log.AssertionFailCount;
                assertion();
                return new CheckResult(name, scope.Log.AssertionFailCount == previous, detail);
            }
            var elapsed = response.Elapsed.TotalMilliseconds;
            var checks = new List<CheckResult>
            {
                Check("HTTP status", $"Expected {test.ExpectedStatus}; received {(int)response.StatusCode}.",
                    () => ((int)response.StatusCode).IsEqualTo(test.ExpectedStatus, "HTTP status")),
                Check("Duration", $"{elapsed:F0} ms / {test.MaxDurationMs} ms maximum.",
                    () => elapsed.IsLessThanOrEqualTo((double)test.MaxDurationMs, "Duration"))
            };
            if (test.Contains.Length > 0)
                checks.Add(Check("Response text", "Case-sensitive substring match.",
                    () => response.Content.ContainsText(test.Contains, false, "Response text")));
            if (test.JsonPath.Length > 0)
            {
                var json = CheckJson(response.Content, test.JsonPath, test.JsonValue);
                checks.Add(Check(json.Name, json.Detail, () => json.Passed.IsTrue("JSON value")));
            }
            return new TestResult(test.Name, (int)response.StatusCode, elapsed, response.Content, checks);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new TestResult(test.Name, null, 0, "", [], "Request exceeded the HTTP client timeout.");
        }
        catch (HttpRequestException ex)
        {
            return new TestResult(test.Name, null, 0, "", [], ex.Message);
        }
    }

    private static CheckResult CheckJson(string content, string path, string expected)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            var value = document.RootElement;
            foreach (Match segment in PathSegments().Matches(path))
            {
                if (segment.Groups[1].Success)
                {
                    if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(segment.Groups[1].Value, out value))
                        return new CheckResult("JSON value", false, $"Path '{path}' was not found.");
                }
                else
                {
                    if (value.ValueKind != JsonValueKind.Array ||
                        !int.TryParse(segment.Groups[2].Value, out var index) || index >= value.GetArrayLength())
                        return new CheckResult("JSON value", false, $"Path '{path}' was not found.");
                    value = value[index];
                }
            }
            return new CheckResult("JSON value",
                JsonNode.DeepEquals(JsonNode.Parse(value.GetRawText()), JsonNode.Parse(expected)),
                $"Value at {path} compared with expected JSON.");
        }
        catch (JsonException)
        {
            return new CheckResult("JSON value", false, "Response is not valid JSON.");
        }
    }

    public void Dispose()
    {
        if (ownsClient) httpClient.Dispose();
    }
}
