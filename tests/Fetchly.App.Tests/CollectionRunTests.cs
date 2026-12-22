using System.Net;
using System.Text;
using System.Xml.Linq;
using Fetchly.App.Cli;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class CollectionRunTests
{
    private static HttpResponseMessage Json(string body)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        response.Headers.Add("X-Session", "s-1");
        return response;
    }

    private static bool Rejects(Action action)
    {
        try { action(); return false; }
        catch (InvalidDataException) { return true; }
    }

    [TestMethod]
    public async Task CapturedValuesReachLaterTestsAndDisappearWhenNoLongerReturned()
    {
        using var scope = TestLogs.BeginScope();
        var urls = new List<string>();
        var body = """{"id":42}""";
        using var client = new HttpClient(new StubHandler(request => { urls.Add(request.RequestUri!.ToString()); return Json(body); }));
        using var runner = new FetchlyTestRunner(client);
        var create = new ApiTest { Url = "https://example.com/pets", Captures = "petId = $.id\nsession = header x-session" };
        var read = new ApiTest
        {
            Url = "https://example.com/pets/{{petId}}?s={{session}}",
            Checks = [new() { Name = "Same id", Kind = "JSON equals", Path = "$.id", Expected = "{{petId}}" }]
        };
        var values = new Dictionary<string, string>();
        CollectionRun.Preflight([create, read], values);
        Rejects(() => CollectionRun.Preflight([read, create], values)).IsEqualTo(true);

        (await CollectionRun.RunAsync(runner, create, values)).Passed.IsEqualTo(true);
        (await CollectionRun.RunAsync(runner, read, values)).Passed.IsEqualTo(true);
        urls.Last().IsEqualTo("https://example.com/pets/42?s=s-1");

        body = "{}";
        (await CollectionRun.RunAsync(runner, create, values)).Passed.IsEqualTo(false);
        var orphan = await CollectionRun.RunAsync(runner, read, values);
        (orphan.Error ?? "").ContainsText("petId");
        urls.Count.IsEqualTo(3);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [DataRow("JSON contains", "$.tags", "a", true)]
    [DataRow("JSON contains", "$.tags", "z", false)]
    [DataRow("JSON contains", "$.name", "il", true)]
    [DataRow("JSON matches", "$.name", "^M.*o$", true)]
    [DataRow("JSON at least", "$.count", "3", true)]
    [DataRow("JSON at most", "$.count", "2.5", false)]
    [DataRow("JSON at least", "$.name", "0", false)]
    [DataRow("JSON length", "$.tags", "2", true)]
    [DataRow("JSON length", "$.count", "1", false)]
    [DataRow("JSON equals", "$['odd key']", "1", true)]
    [DataRow("Header equals", "x-session", "s-1", true)]
    [DataRow("Header contains", "Content-Type", "json", true)]
    [DataRow("Header exists", "X-Missing", "", false)]
    public async Task EvaluatesValueAndHeaderChecks(string kind, string path, string expected, bool passes)
    {
        using var scope = TestLogs.BeginScope();
        using var client = new HttpClient(new StubHandler(_ => Json("""{"name":"Milo","count":3,"tags":["a","b"],"odd key":1}""")));
        using var runner = new FetchlyTestRunner(client);
        var result = await runner.RunAsync(new ApiTest
        {
            Url = "https://example.com",
            Checks = [new() { Name = "Check", Kind = kind, Path = path, Expected = expected }]
        }, new Dictionary<string, string>());
        result.Checks.Last().Passed.IsEqualTo(passes);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public void CurlCommandsSurviveQuotingAndDoNotExposePrivateValues()
    {
        using var scope = TestLogs.BeginScope();
        var test = CurlCommand.Parse("curl -sSL -XPUT 'https://example.com/a?b=1&c=2' \\\n -H \"X-Note: say \\\"hi\\\"\" --data-raw $'it\\'s \\u0041'", out var notes);
        $"{test.Method} {test.Url}".IsEqualTo("PUT https://example.com/a?b=1&c=2");
        test.Headers.ContainsText("X-Note: say \"hi\"");
        test.Headers.ContainsText("application/x-www-form-urlencoded");
        test.Body.IsEqualTo("it's A");
        notes.Count.IsEqualTo(1);

        test.Headers += "\nAuthorization: Bearer {{token}}";
        var text = CurlCommand.Format(test, new Dictionary<string, string>());
        text.ContainsText("Bearer {{token}}");
        var copy = CurlCommand.Parse(text, out _);
        $"{copy.Method} {copy.Url} {copy.Headers} {copy.Body}".IsEqualTo($"{test.Method} {test.Url} {test.Headers} {test.Body}");

        Rejects(() => CurlCommand.Parse("curl https://example.com | sh", out _)).IsEqualTo(true);
        Rejects(() => CurlCommand.Parse("curl -F a=b https://example.com", out _)).IsEqualTo(true);
        Rejects(() => CurlCommand.Parse("curl 'https://example.com", out _)).IsEqualTo(true);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public void SchemaBodiesHandleReferencesCompositionAndRecursion()
    {
        using var scope = TestLogs.BeginScope();
        var project = OpenApiImporter.Parse("""
            {"openapi":"3.1.0","paths":{"/a":{"post":{"requestBody":{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/Node"}}}}},
            "put":{"requestBody":{"content":{"application/json":{"schema":{"$ref":"other.json#/X"}}}}}}},
            "components":{"schemas":{"Base":{"properties":{"kind":{"enum":["x","y"]}}},
            "Node":{"allOf":[{"$ref":"#/components/schemas/Base"}],"properties":{"id":{"type":"integer","readOnly":true},
            "name":{"type":["null","string"]},"children":{"type":"array","items":{"$ref":"#/components/schemas/Node"}}}}}}}
            """);
        var body = project.Operations.Single(item => item.Method == "POST").Body;
        body.StartsWith("""{"kind":"x","name":"string","children":[{"kind":"x",""").IsEqualTo(true);
        body.Contains("\"id\"").IsEqualTo(false);
        project.Operations.Single(item => item.Method == "PUT").Body.IsEqualTo("");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task CommandLineUsesTheEnvironmentAndReportsFailures()
    {
        using var scope = TestLogs.BeginScope();
        var folder = Directory.CreateTempSubdirectory("fetchly-cli-").FullName;
        try
        {
            var path = Path.Combine(folder, "demo.fetchly.json");
            var report = Path.Combine(folder, "report.xml");
            await ProjectStore.SaveAsync(new ApiProject
            {
                Name = "Demo",
                Variables = new() { ["tenant"] = "a" },
                Environments = [new() { Name = "Staging", BaseUrl = "https://staging.example.com/", Variables = new() { ["tenant"] = "b" } }],
                Tests = [new() { Name = "Good", Url = "{{baseUrl}}/{{tenant}}" }, new() { Name = "Bad", ExpectedStatus = 404 }, new() { Name = "Later" }]
            }, path);
            var urls = new List<string>();
            using var client = new HttpClient(new StubHandler(request => { urls.Add(request.RequestUri!.ToString()); return Json("{}"); }));
            using var runner = new FetchlyTestRunner(client);
            var output = new StringWriter();
            (await RunCommand.ExecuteAsync([path, "--env", "staging", "--junit", report, "--bail"], runner, output, output)).IsEqualTo(1);
            urls[0].IsEqualTo("https://staging.example.com/b");
            output.ToString().ContainsText("1 passed, 1 failed, 1 not run.");
            var suite = XDocument.Load(report).Root!.Element("testsuite")!;
            $"{suite.Attribute("tests")!.Value} {suite.Attribute("failures")!.Value}".IsEqualTo("2 1");
            (await RunCommand.ExecuteAsync([path, "--env", "prod"], runner, output, output)).IsEqualTo(2);
            urls.Count.IsEqualTo(2);
        }
        finally { Directory.Delete(folder, true); }
        scope.Log.ThrowIfFailed();
    }
}
