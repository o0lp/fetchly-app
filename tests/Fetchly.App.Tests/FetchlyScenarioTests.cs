using System.Net;
using System.Text;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class FetchlyScenarioTests
{
    private sealed class ScenarioHandler : HttpMessageHandler
    {
        public readonly List<string> Requests = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"co-42"}""", Encoding.UTF8, "application/json")
            });
        }
    }

    [TestMethod]
    public async Task LoadsFetchlyDefinitionsAtRuntimeAndSharesCapturesWithTheCaller()
    {
        using var scope = TestLogs.BeginScope();
        var folder = Directory.CreateTempSubdirectory("fetchly-scenario-");
        try
        {
            var path = Path.Combine(folder.FullName, "checkout.fetchly.json");
            await ProjectStore.SaveAsync(new ApiProject
            {
                BaseUrl = "https://default.example.com",
                Variables = new() { ["tenant"] = "default" },
                Environments = [new() { Name = "QA", BaseUrl = "https://qa.example.com/", Variables = new() { ["tenant"] = "qa" } }],
                Tests =
                [
                    new() { Name = "Create checkout", Url = "{{baseUrl}}/checkouts?tenant={{tenant}}", Captures = "checkoutId = $.id" },
                    new() { Name = "Open checkout", Url = "{{baseUrl}}/checkouts/{{checkoutId}}?tenant={{tenant}}" }
                ]
            }, path);

            var handler = new ScenarioHandler();
            using var client = new HttpClient(handler);
            using var runner = new FetchlyTestRunner(client);
            using var scenario = await FetchlyScenario.LoadAsync(path, runner, "qa",
                new Dictionary<string, string> { ["tenant"] = "test-run" });
            scenario.TestNames.Count.IsEqualTo(2);
            (await scenario.RunAsync("Create checkout")).Passed.IsEqualTo(true);
            scenario.GetVariable("checkoutId").IsEqualTo("co-42");
            (await scenario.RunAsync("Open checkout")).Passed.IsEqualTo(true);
            handler.Requests[0].IsEqualTo("https://qa.example.com/checkouts?tenant=test-run");
            handler.Requests[1].IsEqualTo("https://qa.example.com/checkouts/co-42?tenant=test-run");
            scenario.Variables["checkoutId"].IsEqualTo("co-42");
            scope.Log.ThrowIfFailed();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [TestMethod]
    public async Task MissingCapturedValueFailsBeforeSendingTheNextRequest()
    {
        using var scope = TestLogs.BeginScope();
        var folder = Directory.CreateTempSubdirectory("fetchly-scenario-");
        try
        {
            var path = Path.Combine(folder.FullName, "checkout.fetchly.json");
            await ProjectStore.SaveAsync(new ApiProject
            {
                Tests = [new() { Name = "Open checkout", Url = "https://example.com/{{checkoutId}}" }]
            }, path);
            var handler = new ScenarioHandler();
            using var client = new HttpClient(handler);
            using var runner = new FetchlyTestRunner(client);
            using var scenario = await FetchlyScenario.LoadAsync(path, runner);
            var failed = false;
            try { await scenario.RunAsync("Open checkout"); }
            catch (InvalidDataException ex) { failed = ex.Message.Contains("checkoutId", StringComparison.Ordinal); }
            failed.IsEqualTo(true);
            handler.Requests.Count.IsEqualTo(0);
            scope.Log.ThrowIfFailed();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
