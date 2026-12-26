using System.Net;
using System.Text;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Automation.MSTest;
using Softly.Extensions;
using Softly;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class ImportTests : SoftlyTest
{
    private const string Definition = """
        {"openapi":"3.1.0","info":{"title":"Pet API"},"servers":[{"url":"/api"}],
         "paths":{"/pets/{id}":{"parameters":[{"$ref":"#/components/parameters/Id"}],
         "get":{"summary":"Find pet","tags":["Pets"]},
         "post":{"requestBody":{"content":{"application/json":{"example":{"name":"Milo"}}}}}}},
         "components":{"parameters":{"Id":{"in":"path","name":"id","required":true}}}}
        """;

    [TestMethod]
    public void ImportsOperationsParametersAndExamples()
    {
        var result = OpenApiImporter.Parse(Definition, new Uri("https://example.com/docs/openapi.json"));
        result.Name.IsEqualTo("Pet API");
        result.BaseUrl.IsEqualTo("https://example.com/api");
        result.Operations.Count.IsEqualTo(2);
        result.Operations[0].Parameters[0].IsEqualTo("path: id (required)");
        result.Operations[1].Body.IsEqualTo("""{"name":"Milo"}""");
    }

    [TestMethod]
    public void ImportsYamlAndLocalReferences()
    {
        var result = OpenApiImporter.Parse("""
            openapi: 3.0.3
            info:
              title: Sample
            paths:
              /health:
                get:
                  summary: Ready
                  requestBody:
                    content:
                      application/json:
                        example:
                          id: 42
                          enabled: true
                  responses:
                    '204':
                      description: Ready
            """);
        result.Operations.Single().Method.IsEqualTo("GET");
        result.Operations.Single().Summary.IsEqualTo("Ready");
        result.Operations.Single().ExpectedStatus.IsEqualTo(204);
        result.Operations.Single().Body.IsEqualTo("""{"id":42,"enabled":true}""");
    }

    [TestMethod]
    public void RejectsUnsupportedAndUnresolvedSources()
    {
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse("""{"swagger":"1.2","paths":{}}"""), "Reject Swagger 1.2");
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse(
            """{"openapi":"3.1.0","paths":{"/pets":{"$ref":"other.yaml"}}}"""), "Reject external reference");
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse(
            """{"openapi":"3.1.0","paths":{"/pets":{"$ref":"#/paths/~1pets"}}}"""), "Reject circular reference");
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse(
            """{"openapi":"3.1.0","servers":[{"url":"https://{region}.example.com"}],"paths":{}}"""), "Reject server variables");
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.RequireHttpUrl("file:///etc/passwd"), "Reject non-HTTP URL");
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.RequireHttpUrl("https://user:password@example.com"), "Reject embedded credentials");
    }

    [TestMethod]
    public async Task ResolvesScalarWithoutExecutingHtmlOrScripts()
    {
        var requested = new List<string>();
        using var client = new HttpClient(new StubHandler(request =>
        {
            requested.Add(request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri.AbsolutePath == "/docs"
                    ? """<html><script id="api-reference" data-url="/openapi.json"></script><script>throw "never execute"</script></html>"""
                    : Definition)
            };
        }));
        var result = await new OpenApiImporter(client).ImportUrlAsync("https://example.com/docs");
        result.Operations.Count.IsEqualTo(2);
        string.Join(",", requested).IsEqualTo("/docs,/openapi.json");
    }

    [TestMethod]
    public async Task RejectsAmbiguousAndCrossOriginScalarSources()
    {
        foreach (var html in new[]
        {
            "<html>No definition here</html>",
            """<script id="api-reference" data-url="https://other.example.com/openapi.json"></script>""",
            """<script id="api-reference" data-url="/a.json"></script><script id="api-reference" data-url="/b.json"></script>"""
        })
        {
            using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) }));
            await Assertions.ThrowsAsync<InvalidDataException>(() => new OpenApiImporter(client).ImportUrlAsync("https://example.com/docs"), "Reject unsupported HTML");
        }
    }

    [TestMethod]
    public async Task BoundsStreamedDefinitions()
    {
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(new string(' ', OpenApiImporter.MaximumBytes + 1)))
        }));
        await Assertions.ThrowsAsync<InvalidDataException>(() =>
            new OpenApiImporter(client).ImportUrlAsync("https://example.com/large.json"), "Bound streamed definitions");
    }

    [TestMethod]
    public void RejectsYamlAliasesAndExcessiveNesting()
    {
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse("""
            openapi: 3.0.3
            info: &info
              title: Sample
            paths:
              /health: *info
            """), "Reject YAML aliases");
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse(
            "openapi: 3.0.3\npaths: " + new string('[', 65) + new string(']', 65)), "Bound YAML nesting");
    }

    [TestMethod]
    public void DoesNotSilentlyImportMalformedOperations()
    {
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse(
            """{"openapi":"3.1.0","paths":{"/pets":{"get":null}}}"""), "Reject null operation");
        Assertions.Throws<InvalidDataException>(() => OpenApiImporter.Parse(
            """{"openapi":"3.1.0","servers":{},"paths":{}}"""), "Reject malformed server collection");
        var project = OpenApiImporter.Parse(
            """{"openapi":"3.1.0","paths":{"x-team":"qa","/health":{"get":{}}}}""");
        project.Operations.Count.IsEqualTo(1);
    }
}

internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(respond(request));
    }
}
