using System.Net;
using System.Text;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;
using Softly;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class NamedChecksTests
{
    [TestMethod]
    public async Task EvaluatesIndependentChecksIncludingMissingNullAndStructuredValues()
    {
        using var scope = TestLogs.BeginScope();
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"nil":null,"flag":false,"zero":0,"empty":"","obj":{"a":[1,2],"b":true}}""")
        }));
        using var runner = new FetchlyTestRunner(client);
        var test = new ApiTest { Url = "https://example.com", Checks =
        [
            new() { Name = "Null is present", Kind = "JSON exists", Path = "$.nil" },
            new() { Name = "Missing is missing", Kind = "JSON missing", Path = "$.absent" },
            new() { Name = "False", Kind = "JSON equals", Path = "$.flag", Expected = "false" },
            new() { Name = "Zero", Kind = "JSON equals", Path = "$.zero", Expected = "0" },
            new() { Name = "Empty", Kind = "JSON equals", Path = "$.empty", Expected = "\"\"" },
            new() { Name = "Object", Kind = "JSON equals", Path = "$.obj", Expected = """{"b":true,"a":[1,2]}""" },
            new() { Name = "Array", Kind = "JSON type", Path = "$.obj.a", Expected = "array" },
            new() { Name = "Array values", Kind = "JSON equals", Path = "$.obj.a", Expected = "[1,2]" },
            new() { Name = "Out of range", Kind = "JSON missing", Path = "$.obj.a[9999999999999999999999999]" },
            new() { Name = "Boolean", Kind = "JSON type", Path = "$.flag", Expected = "boolean" },
            new() { Name = "Null", Kind = "JSON type", Path = "$.nil", Expected = "null" },
            new() { Name = "Missing is not null", Kind = "JSON equals", Path = "$.absent", Expected = "null" },
            new() { Name = "Wrong type", Kind = "JSON type", Path = "$.zero", Expected = "string" },
            new() { Name = "Status", Kind = "HTTP status", Expected = "200" },
            new() { Name = "Time", Kind = "Maximum duration", Expected = "300000" },
            new() { Name = "Text", Kind = "Response contains", Expected = "flag" }
        ] };
        var result = await runner.RunAsync(test, new Dictionary<string, string>());
        result.Checks.Count.IsEqualTo(18);
        result.Checks.Count(x => !x.Passed).IsEqualTo(2);
        result.Checks.Single(x => x.Name == "Missing is not null").Detail.Contains("missing").IsEqualTo(true);
        var wrongType = result.Checks.Single(x => x.Name == "Wrong type");
        $"{wrongType.Path} {wrongType.Expected} {wrongType.Received}".IsEqualTo("$.zero string number");
        result.Checks.Single(x => x.Name == "Wrong type").Detail.Contains("number").IsEqualTo(true);
        result.Passed.IsEqualTo(false);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task MalformedResponsesFailEvenMissingChecksAndBadConfigurationNeverSends()
    {
        using var scope = TestLogs.BeginScope();
        var calls = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not JSON") };
        }));
        using var runner = new FetchlyTestRunner(client);
        var test = new ApiTest { Url = "https://example.com", Checks =
            [new() { Name = "Missing", Kind = "JSON missing", Path = "$.absent" }] };
        var result = await runner.RunAsync(test, new Dictionary<string, string>());
        result.Checks.Last().Passed.IsEqualTo(false);
        result.Checks.Last().Detail.IsEqualTo("Response is not valid JSON.");
        foreach (var check in new[]
        {
            new ApiCheck { Kind = "JSON equals", Path = "$..bad", Expected = "1" },
            new ApiCheck { Kind = "JSON type", Path = "$", Expected = "invalid" },
            new ApiCheck { Kind = "HTTP status", Expected = "999" },
            new ApiCheck { Kind = "Response contains", Expected = "" },
            new ApiCheck { Kind = "unknown" }
        })
        {
            test.Checks = [check];
            await Assertions.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(test, new Dictionary<string, string>()), "Reject invalid check");
        }
        test.Checks = [new ApiCheck { Kind = "JSON equals", Path = "$", Expected = "{" }];
        await Assertions.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(test, new Dictionary<string, string>()), "Reject invalid JSON literal");
        calls.IsEqualTo(1);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task VersionOneMigratesWithoutLosingAlwaysOnChecksAndCurrentVersionRoundTrips()
    {
        using var scope = TestLogs.BeginScope();
        var path = Path.Combine(Path.GetTempPath(), $"fetchly-checks-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, """{"FormatVersion":1,"Tests":[{"Url":"https://example.com","ExpectedStatus":204,"MaxDurationMs":17}]}""");
            var project = await ProjectStore.LoadAsync(path);
            project.FormatVersion.IsEqualTo(ApiProject.CurrentFormat);
            var test = project.Tests.Single();
            test.ExpectedStatus.IsEqualTo(204);
            test.MaxDurationMs.IsEqualTo(17);
            test.Checks.Count.IsEqualTo(0);
            using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
            using var runner = new FetchlyTestRunner(client);
            var result = await runner.RunAsync(test, new Dictionary<string, string>());
            result.Checks.Count.IsEqualTo(2);
            result.Checks.First().Passed.IsEqualTo(false);
            test.Checks.Add(new ApiCheck { Name = "second", Kind = "JSON missing", Path = "$.secret" });
            await ProjectStore.SaveAsync(project, path);
            var loaded = await ProjectStore.LoadAsync(path);
            loaded.Tests.Single().Checks.Single().Name.IsEqualTo("second");
            loaded.Tests.Single().Checks.Single().Kind.IsEqualTo("JSON missing");
            await File.WriteAllTextAsync(path, """{"Tests":[{"ExpectedStatus":202,"MaxDurationMs":20}]}""");
            var unversioned = await ProjectStore.LoadAsync(path);
            unversioned.FormatVersion.IsEqualTo(ApiProject.CurrentFormat);
            unversioned.Tests.Single().ExpectedStatus.IsEqualTo(202);
            await File.WriteAllTextAsync(path, """{"FormatVersion":1,"Tests":[{"Checks":[{"Name":"not legacy"}]}]}""");
            await Assertions.ThrowsAsync<InvalidDataException>(() => ProjectStore.LoadAsync(path), "Reject named checks in version 1");
            await File.WriteAllTextAsync(path, """{"FormatVersion":99}""");
            await Assertions.ThrowsAsync<InvalidDataException>(() => ProjectStore.LoadAsync(path), "Reject future versions");
            scope.Log.ThrowIfFailed();
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void PreflightValidatesRequestsWithoutSending()
    {
        using var scope = TestLogs.BeginScope();
        FetchlyTestRunner.ValidateRequest(new ApiTest
        {
            Url = "{{baseUrl}}/pets",
            Headers = "Authorization: Bearer {{token}}",
            Checks = [new ApiCheck { Name = "ok", Kind = "JSON type", Path = "$.ok", Expected = "boolean" }]
        }, new Dictionary<string, string> { ["baseUrl"] = "https://example.com", ["token"] = "secret" });
        Assertions.Throws<InvalidDataException>(() => FetchlyTestRunner.ValidateRequest(
            new ApiTest { Url = "https://example.com", Headers = "invalid header" },
            new Dictionary<string, string>()), "Reject malformed headers during preflight");
        Assertions.Throws<InvalidDataException>(() => FetchlyTestRunner.ValidateRequest(
            new ApiTest { Url = "{{missing}}" }, new Dictionary<string, string>()), "Reject missing variables during preflight");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RedactsNamedExpectedAndActualDiagnosticsBeforeTruncation()
    {
        using var scope = TestLogs.BeginScope();
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"value":"private-token"}""")
        }));
        using var runner = new FetchlyTestRunner(client);
        var result = await runner.RunAsync(new ApiTest { Url = "https://example.com", Checks =
            [new() { Name = "private-token", Kind = "JSON equals", Path = "$.value", Expected = "\"other-private-token\"" }] },
            new Dictionary<string, string> { ["token"] = "private-token" });
        var report = new StringBuilder();
        ResultPresentation.Append(report, result, ["private-token"]);
        report.ToString().Contains("private-token").IsEqualTo(false);
        report.ToString().Contains("[redacted]").IsEqualTo(true);
        scope.Log.ThrowIfFailed();
    }
}
