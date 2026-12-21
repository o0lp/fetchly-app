using System.Net;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;
using Softly;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class ExecutionTests
{
    [TestMethod]
    public async Task SendsThroughFetchlyAndEvaluatesAllAssertions()
    {
        using var scope = TestLogs.BeginScope();
        string? actualUrl = null;
        string? actualAuthorization = null;
        string? actualBody = null;
        string? contentType = null;
        using var client = new HttpClient(new StubHandler(request =>
        {
            actualUrl = request.RequestUri!.ToString();
            actualAuthorization = request.Headers.Authorization?.ToString();
            actualBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            contentType = request.Content.Headers.ContentType?.MediaType;
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("""{"items":[{"id":42}],"ready":true}""")
            };
        }));
        using var runner = new FetchlyTestRunner(client);
        var test = new ApiTest
        {
            Name = "Create pet",
            Method = "POST",
            Url = "{{baseUrl}}/pets?q={{query}}",
            Headers = "Authorization: Bearer {{token}}\nContent-Type: application/json",
            Body = """{"name":"{{petName}}"}""",
            ExpectedStatus = 201,
            Contains = "ready",
            JsonPath = "$.items[0].id",
            JsonValue = "42",
            MaxDurationMs = 300000
        };
        var result = await runner.RunAsync(test, new Dictionary<string, string>
        {
            ["baseUrl"] = "https://example.com",
            ["query"] = "cat",
            ["token"] = "private",
            ["petName"] = "Milo"
        });
        actualUrl!.IsEqualTo("https://example.com/pets?q=cat");
        actualAuthorization!.IsEqualTo("Bearer private");
        actualBody!.IsEqualTo("""{"name":"Milo"}""");
        contentType!.IsEqualTo("application/json");
        result.StatusCode!.Value.IsEqualTo(201);
        result.Checks.Count.IsEqualTo(4);
        result.Passed.IsEqualTo(true);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ReportsFailedAndMissingJsonAssertionsWithoutCrashing()
    {
        using var scope = TestLogs.BeginScope();
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("""{"id":null}""")
        }));
        using var runner = new FetchlyTestRunner(client);
        var result = await runner.RunAsync(new ApiTest
        {
            Url = "https://example.com/missing",
            JsonPath = "$.missing",
            JsonValue = "null",
            Contains = "absent"
        }, new Dictionary<string, string>());
        result.Passed.IsEqualTo(false);
        result.Checks.Count(check => !check.Passed).IsEqualTo(3);
        var nullResult = await runner.RunAsync(new ApiTest
        {
            Url = "https://example.com/null",
            ExpectedStatus = 404,
            JsonPath = "$.id",
            JsonValue = "null"
        }, new Dictionary<string, string>());
        nullResult.Passed.IsEqualTo(true);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ValidatesBeforeSendingAndPropagatesCancellation()
    {
        using var scope = TestLogs.BeginScope();
        var calls = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }));
        using var runner = new FetchlyTestRunner(client);
        await Assertions.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(
            new ApiTest { Url = "file:///tmp/test" }, new Dictionary<string, string>()), "Reject non-HTTP destination");
        await Assertions.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(
            new ApiTest { Url = "https://example.com", JsonPath = "$..anything", JsonValue = "1" }, new Dictionary<string, string>()), "Reject unsupported JSON path");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assertions.ThrowsAsync<OperationCanceledException>(() =>
            runner.RunAsync(new ApiTest { Url = "https://example.com" }, new Dictionary<string, string>(), cancelled.Token), "Propagate cancellation");
        calls.IsEqualTo(0);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ReportsTransportFailureAsFailure()
    {
        using var scope = TestLogs.BeginScope();
        using var client = new HttpClient(new StubHandler(_ => throw new HttpRequestException("Connection unavailable")));
        using var runner = new FetchlyTestRunner(client);
        var result = await runner.RunAsync(new ApiTest { Url = "https://example.com" }, new Dictionary<string, string>());
        result.Passed.IsEqualTo(false);
        result.Error!.IsEqualTo("Connection unavailable");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RejectsInvalidJsonAndOutOfRangeArrayPaths()
    {
        using var scope = TestLogs.BeginScope();
        foreach (var response in new[] { "not json", """{"items":[]}""" })
        {
            using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response)
            }));
            using var runner = new FetchlyTestRunner(client);
            var result = await runner.RunAsync(new ApiTest
            {
                Url = "https://example.com",
                JsonPath = "$.items[99999999999999999999999999]",
                JsonValue = "42"
            }, new Dictionary<string, string>());
            result.Passed.IsEqualTo(false);
            result.Checks.Last().Name.IsEqualTo("JSON value");
            result.Checks.Last().Passed.IsEqualTo(false);
        }
        scope.Log.ThrowIfFailed();
    }
}
