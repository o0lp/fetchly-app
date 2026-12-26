using System.Net;
using System.Text;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly;
using Softly.Automation.MSTest;
using Softly.Extensions;
using TestResult = Fetchly.App.Core.TestResult;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class RequestOptionTests : SoftlyTest
{
    private const string Address = "https://example.com/a";
    private static readonly Dictionary<string, string> NoVariables = [];

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static async Task<(string Url, string Authorization, string Key)> SendAsync(ApiAuth auth, string url = Address, string headers = "",
        Dictionary<string, string>? variables = null)
    {
        (string, string, string) sent = default;
        using var client = new HttpClient(new StubHandler(request =>
        {
            sent = (request.RequestUri!.AbsoluteUri, request.Headers.TryGetValues("Authorization", out var values) ? values.Single() : "",
                request.Headers.TryGetValues("X-Key", out var keys) ? keys.Single() : "");
            return Json("{}");
        }));
        using var runner = new FetchlyTestRunner(client);
        await runner.RunAsync(new ApiTest { Url = url, Auth = auth, Headers = headers }, variables ?? NoVariables);
        return sent;
    }

    [TestMethod]
    public async Task SendsEachKindOfFixedCredential()
    {
        (await SendAsync(new() { Kind = ApiAuth.Bearer, Token = "{{t}}" }, variables: new() { ["t"] = "abc" })).Authorization.IsEqualTo("Bearer abc");
        (await SendAsync(new() { Kind = ApiAuth.Basic, Username = "Aladdin", Password = "open sesame" })).Authorization
            .IsEqualTo("Basic QWxhZGRpbjpvcGVuIHNlc2FtZQ==");
        (await SendAsync(new() { Kind = ApiAuth.ApiKey, KeyName = "X-Key", KeyValue = "k" })).Key.IsEqualTo("k");
        (await SendAsync(new() { Kind = ApiAuth.ApiKey, KeyName = "key", KeyValue = "a b&c", KeyInQuery = true }, Address + "?x=1%202")).Url
            .IsEqualTo(Address + "?x=1%202&key=a%20b%26c");
        // A value left over from another kind is not used, even when its variable is missing.
        (await SendAsync(new() { Kind = ApiAuth.None, Token = "{{missing}}" })).Authorization.IsEqualTo("");
    }

    [TestMethod]
    public async Task RejectsIncompleteOrConflictingCredentialsBeforeSending()
    {
        foreach (var kind in ApiAuth.Kinds.Skip(1).Append("Unknown"))
            await Assertions.ThrowsAsync<InvalidDataException>(() => SendAsync(new() { Kind = kind }), $"Incomplete {kind}");
        await Assertions.ThrowsAsync<InvalidDataException>(() => SendAsync(new() { Kind = ApiAuth.Bearer, Token = "a" }, headers: "authorization: b"), "Two sign-ins");
        try
        {
            await SendAsync(new() { Kind = ApiAuth.Bearer, Token = "secret\nvalue" });
            true.IsEqualTo(false, "A token with a line break must be rejected");
        }
        catch (InvalidDataException ex) { ex.Message.Contains("secret").IsEqualTo(false); }
    }

    [TestMethod]
    public async Task ProjectAuthAppliesUnlessTheTestSetsItsOwn()
    {
        var project = new ApiProject { Auth = new() { Kind = ApiAuth.Bearer, Token = "shared" } };
        project.Resolve(new ApiTest()).Auth.Token.IsEqualTo("shared");
        project.Resolve(new ApiTest { Auth = new() }).Auth.Kind.IsEqualTo(ApiAuth.None);
        project.Resolve(new ApiTest { Headers = "Accept: */*\nAuthorization: own" }).Auth.Kind.IsEqualTo(ApiAuth.None);
        var values = new Dictionary<string, string>();
        await Assertions.ThrowsAsync<InvalidDataException>(() => Task.Run(() => CollectionRun.Preflight(
            [project.Resolve(new ApiTest { Url = Address, Auth = new() { Kind = ApiAuth.Bearer, Token = "{{absent}}" } })], values)), "Missing token");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ClientCredentialsAreExchangedOnceAndMasked(bool inBody)
    {
        var tokenRequests = new List<string>();
        var authorizations = new List<string?>();
        using var client = new HttpClient(new StubHandler(request =>
        {
            if (request.RequestUri!.Host == "login.example.com")
            {
                tokenRequests.Add($"{request.Headers.Authorization} {request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()}");
                return Json("""{"access_token":"issued-token","expires_in":3600}""");
            }
            authorizations.Add(request.Headers.Authorization?.ToString());
            return Json("""{"echo":"issued-token client-secret"}""");
        }));
        using var runner = new FetchlyTestRunner(client);
        var test = new ApiTest
        {
            Url = Address,
            Auth = new()
            {
                Kind = ApiAuth.ClientCredentials, TokenUrl = "https://login.example.com/token", ClientId = "id", ClientSecret = "client-secret",
                Scope = "read write", CredentialsInBody = inBody
            }
        };
        await runner.RunAsync(test, NoVariables);
        var result = await runner.RunAsync(test, NoVariables);

        tokenRequests.Single().IsEqualTo(inBody
            ? " grant_type=client_credentials&scope=read+write&client_id=id&client_secret=client-secret"
            : "Basic aWQ6Y2xpZW50LXNlY3JldA== grant_type=client_credentials&scope=read+write");
        string.Join(',', authorizations).IsEqualTo("Bearer issued-token,Bearer issued-token");
        ResultPresentation.Prepare(result, []).Body.IsEqualTo("""{"echo":"[redacted] [redacted]"}""");
    }

    [TestMethod]
    [DataRow(401, """{"error":"client-secret"}""")]
    [DataRow(200, """{"token":"x"}""")]
    [DataRow(200, "not json")]
    public async Task AFailedTokenRequestFailsTheTestWithoutSendingIt(int status, string body)
    {
        var calls = 0;
        using var client = new HttpClient(new StubHandler(_ => { calls++; return Json(body, (HttpStatusCode)status); }));
        using var runner = new FetchlyTestRunner(client);
        var result = await runner.RunAsync(new ApiTest
        {
            Url = Address, ExpectedStatus = status,
            Auth = new() { Kind = ApiAuth.ClientCredentials, TokenUrl = "https://login.example.com", ClientId = "id", ClientSecret = "client-secret" }
        }, NoVariables);
        result.Passed.IsEqualTo(false);
        result.Error!.ContainsText("token");
        result.Error!.Contains("client-secret").IsEqualTo(false);
        calls.IsEqualTo(1);
    }

    [TestMethod]
    public async Task SendsFormsAndFilesFromTheProjectFolderOnly()
    {
        var folder = Directory.CreateTempSubdirectory("fetchly-files-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "project", "data"));
            await File.WriteAllTextAsync(Path.Combine(folder, "outside.txt"), "outside");
            await File.WriteAllTextAsync(Path.Combine(folder, "project", "data", "pets.csv"), "id\n1");
            var bodies = new List<string>();
            using var client = new HttpClient(new StubHandler(request =>
            {
                bodies.Add($"{request.Content!.Headers.ContentType} {request.Content.ReadAsStringAsync().GetAwaiter().GetResult()}");
                return Json("{}");
            }));
            using var runner = new FetchlyTestRunner(client);
            Task<TestResult> Send(string kind, string body, string? root) => runner.RunAsync(
                new ApiTest { Url = Address, Method = "POST", BodyKind = kind, Body = body, Folder = root }, NoVariables);
            var project = Path.Combine(folder, "project");

            await Send(RequestBody.Form, "name=Milo & co\ntag=a\ntag=b", null);
            bodies[0].IsEqualTo("application/x-www-form-urlencoded name=Milo+%26+co&tag=a&tag=b");
            await Send(RequestBody.Multipart, "note=hi\nfile=@data/pets.csv;type=text/csv", project);
            bodies[1].StartsWith("multipart/form-data; boundary=").IsEqualTo(true);
            bodies[1].ContainsText("name=\"note\"");
            bodies[1].ContainsText("Content-Type: text/csv");
            bodies[1].ContainsText("filename=\"pets.csv\"");
            bodies[1].ContainsText("id\n1");

            foreach (var path in new[] { "../outside.txt", Path.Combine(folder, "outside.txt"), "data/missing.csv", "data" })
                await Assertions.ThrowsAsync<InvalidDataException>(() => Send(RequestBody.Multipart, $"file=@{path}", project), $"Upload {path}");
            await Assertions.ThrowsAsync<InvalidDataException>(() => Send(RequestBody.Multipart, "file=@data/pets.csv", null), "Unsaved project");
            if (!OperatingSystem.IsWindows())
            {
                File.CreateSymbolicLink(Path.Combine(project, "link.txt"), Path.Combine(folder, "outside.txt"));
                Directory.CreateSymbolicLink(Path.Combine(project, "up"), folder);
                foreach (var path in new[] { "link.txt", "up/outside.txt" })
                    await Assertions.ThrowsAsync<InvalidDataException>(() => Send(RequestBody.Multipart, $"file=@{path}", project), $"Upload {path}");
            }
            bodies.Count.IsEqualTo(2);
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public async Task TimeoutIsSetPerTest()
    {
        await using var server = new LoopbackServer(_ => null);
        using var runner = new FetchlyTestRunner();
        var result = await runner.RunAsync(new ApiTest { Url = server.Url, TimeoutSeconds = 1 }, NoVariables);
        result.Error!.IsEqualTo("No complete response within 1 seconds.");
        result.Passed.IsEqualTo(false);
    }

    [TestMethod]
    public async Task RetriesUntilTheTestPassesAndReportsHowOften()
    {
        var calls = 0;
        using var client = new HttpClient(new StubHandler(_ => Json("{}", ++calls % 3 == 0 ? HttpStatusCode.OK : HttpStatusCode.NotFound)));
        using var runner = new FetchlyTestRunner(client);
        var passed = await CollectionRun.RunAsync(runner, new ApiTest { Url = Address, Retries = 5, RetryDelayMs = 0 }, []);
        $"{passed.Passed} {passed.Attempts}".IsEqualTo("True 3");
        var failed = await CollectionRun.RunAsync(runner, new ApiTest { Url = Address, Retries = 1, RetryDelayMs = 0 }, []);
        $"{failed.Passed} {failed.Attempts} {calls}".IsEqualTo("False 2 5");
        var invalid = await CollectionRun.RunAsync(runner, new ApiTest { Url = "file:///a", Retries = 5, RetryDelayMs = 0 }, []);
        $"{invalid.Passed} {invalid.Attempts} {calls}".IsEqualTo("False 1 5");
    }

    [TestMethod]
    public async Task RunsOncePerDataRowAndKeepsTheLastCapture()
    {
        var urls = new List<string>();
        using var client = new HttpClient(new StubHandler(request =>
        {
            urls.Add(request.RequestUri!.Query);
            return Json($$"""{"id":{{urls.Count}}}""");
        }));
        using var runner = new FetchlyTestRunner(client);
        var test = new ApiTest { Name = "Find", Url = Address + "?n={{name}}&s={{status}}", Data = "name,status\n\"a, \"\"b\"\"\",200\r\nc,404\n", Captures = "id = $.id" };
        var values = new Dictionary<string, string> { ["name"] = "shared" };
        CollectionRun.Preflight([test, new ApiTest { Url = Address + "/{{id}}" }], values);
        var names = new List<string>();
        await foreach (var result in CollectionRun.RunRowsAsync(runner, test, values)) names.Add(result.Name);
        string.Join('|', names).IsEqualTo("Find [1: a, \"b\", 200]|Find [2: c, 404]");
        urls[1].IsEqualTo("?n=c&s=404");
        $"{values["id"]} {values["name"]} {values.ContainsKey("status")}".IsEqualTo("2 shared False");
    }

    [TestMethod]
    [DataRow("name")]
    [DataRow("a,a\n1,2")]
    [DataRow("a,b\n1")]
    [DataRow("baseUrl\nx")]
    [DataRow("a\n\"open")]
    [DataRow("a\n\"b\"c")]
    public void RejectsUnusableData(string data) => Assertions.Throws<InvalidDataException>(() => DataRows.Parse(data), "Unusable data");
}
