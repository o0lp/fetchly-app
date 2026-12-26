using System.Net;
using System.Text;
using System.Xml.Linq;
using Fetchly.App.Cli;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Automation.MSTest;
using Softly.Extensions;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class CommandLineTests : SoftlyTest
{
    private string folder = "";
    private readonly List<string> urls = [];

    [TestInitialize]
    public void CreateFolder() => folder = Directory.CreateTempSubdirectory("fetchly-cli-").FullName;

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(folder, true);

    private string InFolder(string name) => Path.Combine(folder, name);

    private async Task<(int Code, string Output)> RunAsync(params string[] options)
    {
        var path = InFolder("demo.fetchly.json");
        await ProjectStore.SaveAsync(new ApiProject
        {
            Name = "Demo <1>",
            BaseUrl = "https://example.com",
            Tests =
            [
                new() { Name = "Good", Url = "{{baseUrl}}/good/{{item}}", Tags = "smoke, read", Data = "item\n1\n2" },
                new() { Name = "Bad", Url = "{{baseUrl}}/bad", Tags = "write", Retries = 1, RetryDelayMs = 0 },
                new() { Name = "Off", Url = "{{baseUrl}}/off", Tags = "old", Enabled = false }
            ]
        }, path);
        urls.Clear();
        using var client = new HttpClient(new StubHandler(request =>
        {
            urls.Add(request.RequestUri!.ToString());
            return new HttpResponseMessage(request.RequestUri.AbsolutePath == "/bad" ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
            {
                Content = new StringContent("""{"html":"<script>alert(1)</script>"}""", Encoding.UTF8, "application/json")
            };
        }));
        using var runner = new FetchlyTestRunner(client);
        var output = new StringWriter();
        return (await RunCommand.ExecuteAsync([path, .. options], runner, output, output), output.ToString());
    }

    [TestMethod]
    public async Task ReportsRowsRetriesAndSkippedTests()
    {
        var (code, output) = await RunAsync("--junit", InFolder("r.xml"), "--html", InFolder("r.html"));
        code.IsEqualTo(1);
        output.ContainsText("PASS  Good [2: 2]");
        output.ContainsText("(sent 2 times)");
        output.ContainsText("2 passed, 1 failed, 0 not run. 1 skipped.");
        var suite = XDocument.Load(InFolder("r.xml")).Root!.Element("testsuite")!;
        $"{suite.Attribute("tests")!.Value} {suite.Attribute("failures")!.Value} {suite.Attribute("skipped")!.Value}".IsEqualTo("4 1 1");
        suite.Elements("testcase").Last().Element("skipped").IsNotNull();

        var html = await File.ReadAllTextAsync(InFolder("r.html"));
        html.Contains("<script").IsEqualTo(false);
        html.ContainsText("Demo &lt;1&gt;: failed");
        html.ContainsText("&lt;script&gt;alert(1)&lt;/script&gt;");
        html.ContainsText("Sent 2 times. The earlier attempts failed.");
        html.ContainsText("<li>Off</li>");
        (html.IndexOf("Bad", StringComparison.Ordinal) < html.IndexOf("Good", StringComparison.Ordinal)).IsEqualTo(true, "Failures come first");
    }

    [TestMethod]
    public async Task SelectsTestsByTagAndName()
    {
        (await RunAsync("--tag", "SMOKE")).Code.IsEqualTo(0);
        string.Join(' ', urls).IsEqualTo("https://example.com/good/1 https://example.com/good/2");
        (await RunAsync("--test", "Bad", "--var", "baseUrl=https://other.example.com/")).Code.IsEqualTo(1);
        urls[0].IsEqualTo("https://other.example.com/bad");

        var (code, output) = await RunAsync("--list", "--tag", "smoke", "--tag", "old");
        $"{code} {output.ReplaceLineEndings("\n")}".IsEqualTo("0 Good  [smoke, read]\n(skipped) Off  [old]\n");
        urls.Count.IsEqualTo(0);
    }

    [TestMethod]
    [DataRow("--tag", "smok")]
    [DataRow("--test", "good")]
    [DataRow("--tag", "old")]
    [DataRow("--var", "novalue")]
    public async Task AFilterThatRunsNothingIsAnError(string option, string value)
    {
        (await RunAsync(option, value)).Code.IsEqualTo(2);
        urls.Count.IsEqualTo(0);
    }

    [TestMethod]
    public async Task OlderProjectsLoadAndUnusedSettingsStayOutOfTheFile()
    {
        var path = InFolder("old.fetchly.json");
        await File.WriteAllTextAsync(path, """{"FormatVersion":3,"Name":"Old","Tests":[{"Name":"A","Url":"https://example.com"}]}""");
        var project = await ProjectStore.LoadAsync(path);
        $"{project.Tests[0].Enabled} {project.Tests[0].TimeoutSeconds} {project.Tests[0].Auth.Kind} {project.Folder}".IsEqualTo($"True 30 {ApiAuth.Inherit} {folder}");
        await ProjectStore.SaveAsync(project, path);
        var saved = await File.ReadAllTextAsync(path);
        saved.Contains("ClientSecret").IsEqualTo(false);
        saved.Contains(folder).IsEqualTo(false);
        saved.ContainsText("\"FormatVersion\": 4");
    }
}
