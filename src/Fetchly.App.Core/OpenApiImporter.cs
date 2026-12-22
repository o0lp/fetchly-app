using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Fetchly.App.Core;

public sealed partial class OpenApiImporter
{
    public const int MaximumBytes = 5 * 1024 * 1024;
    private static readonly HashSet<string> Methods =
        new(["get", "put", "post", "delete", "options", "head", "patch", "trace"], StringComparer.Ordinal);
    private readonly HttpClient client;

    public OpenApiImporter(HttpClient client) => this.client = client;

    public async Task<ApiProject> ImportFileAsync(string path, CancellationToken token = default)
    {
        await using var stream = File.OpenRead(path);
        return Parse(await ReadLimitedAsync(stream, token));
    }

    public async Task<ApiProject> ImportUrlAsync(string url, CancellationToken token = default)
    {
        var source = RequireHttpUrl(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, source);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        var content = await ReadLimitedAsync(stream, token);
        if (!content.TrimStart().StartsWith('<')) return Parse(content, source);

        List<string> links;
        try
        {
            links = ScalarSpec().Matches(content).Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))
                .Distinct(StringComparer.Ordinal).ToList();
        }
        catch (RegexMatchTimeoutException ex)
        {
            throw new InvalidDataException("Scalar page is too complex to resolve. Supply the underlying OpenAPI URL.", ex);
        }
        if (links.Count != 1)
            throw new InvalidDataException("HTML import supports one Scalar data-url only. Supply the underlying OpenAPI JSON/YAML URL for other pages.");
        var spec = new Uri(source, links[0]);
        if (spec.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(spec.UserInfo) ||
            spec.Scheme != source.Scheme || spec.Host != source.Host || spec.Port != source.Port)
            throw new InvalidDataException("Scalar spec must use the same origin. Import its OpenAPI URL explicitly instead.");
        using var specResponse = await client.GetAsync(spec, HttpCompletionOption.ResponseHeadersRead, token);
        specResponse.EnsureSuccessStatusCode();
        await using var specStream = await specResponse.Content.ReadAsStreamAsync(token);
        return Parse(await ReadLimitedAsync(specStream, token), spec);
    }

    [GeneratedRegex("""<script\b(?=[^>]*\bid\s*=\s*["']api-reference["'])[^>]*\bdata-url\s*=\s*["']([^"']+)["'][^>]*>""", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex ScalarSpec();

    public static Uri RequireHttpUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidDataException("Use an absolute HTTP(S) URL without embedded credentials.");
        return uri;
    }

    private static async Task<string> ReadLimitedAsync(Stream stream, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + read > MaximumBytes)
                throw new InvalidDataException("API definition exceeds the 5 MiB limit.");
            output.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(output.ToArray()).TrimStart('\uFEFF');
    }

    public static ApiProject Parse(string content, Uri? source = null)
    {
        if (Encoding.UTF8.GetByteCount(content) > MaximumBytes)
            throw new InvalidDataException("API definition exceeds the 5 MiB limit.");
        JsonObject root;
        try
        {
            if (content.TrimStart().StartsWith('{'))
                root = JsonNode.Parse(content) as JsonObject ?? throw new InvalidDataException("Expected an object.");
            else
            {
                var parser = new Parser(new StringReader(content));
                var depth = 0;
                while (parser.MoveNext())
                {
                    if (parser.Current is AnchorAlias)
                        throw new InvalidDataException("YAML aliases are unsupported. Expand aliases before importing.");
                    if (parser.Current is MappingStart or SequenceStart && ++depth > 64)
                        throw new InvalidDataException("OpenAPI document nesting exceeds 64 levels.");
                    if (parser.Current is MappingEnd or SequenceEnd) depth--;
                }
                var yaml = new DeserializerBuilder().WithDuplicateKeyChecking()
                    .WithAttemptingUnquotedStringTypeDeserialization().Build().Deserialize(new StringReader(content));
                var json = new SerializerBuilder().JsonCompatible().Build().Serialize(yaml);
                root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Expected an object.");
            }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or YamlDotNet.Core.YamlException)
        {
            throw new InvalidDataException("The document is not valid OpenAPI JSON/YAML.", ex);
        }
        var version = Text(root["openapi"]);
        if (!(version.StartsWith("3.0.", StringComparison.Ordinal) || version.StartsWith("3.1.", StringComparison.Ordinal)))
            throw new InvalidDataException("Supported definitions: OpenAPI 3.0.x and 3.1.x. Convert Swagger 2.0 before importing.");
        if (root["paths"] is not JsonObject paths)
            throw new InvalidDataException("OpenAPI definition has no paths object.");
        if (root["servers"] is not null && root["servers"] is not JsonArray)
            throw new InvalidDataException("OpenAPI servers must be an array.");
        var server = Text((root["servers"] as JsonArray)?.FirstOrDefault()?["url"]);
        if (server.Contains('{'))
            throw new InvalidDataException("Resolve OpenAPI server variables before importing.");
        if (server.Length == 0) server = source?.GetLeftPart(UriPartial.Authority) ?? "https://api.example.com";
        if (source is not null && Uri.TryCreate(source, server, out var resolved)) server = resolved.AbsoluteUri;
        RequireHttpUrl(server);
        var project = new ApiProject { Name = Text(root["info"]?["title"], "Imported API"), BaseUrl = server.TrimEnd('/') };
        foreach (var (path, node) in paths)
        {
            if (path.StartsWith("x-", StringComparison.OrdinalIgnoreCase)) continue;
            if (!path.StartsWith('/')) throw new InvalidDataException($"Invalid operation path: {path}");
            var item = Resolve(root, node);
            if (item is not JsonObject entries)
                throw new InvalidDataException($"Expected an operation object for {path}.");
            foreach (var (method, definition) in entries.Where(pair => Methods.Contains(pair.Key)))
            {
                var operation = Resolve(root, definition);
                if (operation is not JsonObject)
                    throw new InvalidDataException($"Expected an operation object for {method} {path}.");
                var parameters = new List<string>();
                foreach (var list in new[] { entries["parameters"], operation?["parameters"] }.OfType<JsonArray>())
                    foreach (var parameter in list)
                    {
                        var value = Resolve(root, parameter);
                        parameters.Add($"{Text(value?["in"])}: {Text(value?["name"])}{(Text(value?["required"]) == "true" ? " (required)" : "")}");
                    }
                var body = ExampleBody(root, Resolve(root, operation?["requestBody"])?["content"]?["application/json"]);
                var successStatus = (operation?["responses"] as JsonObject)?.Select(pair =>
                    int.TryParse(pair.Key, out var code) && code is >= 200 and <= 299 ? code : 0)
                    .Where(code => code > 0).OrderBy(code => code).FirstOrDefault() ?? 0;
                project.Operations.Add(new ApiOperation
                {
                    Method = method.ToUpperInvariant(),
                    Path = path,
                    Summary = Text(operation?["summary"], Text(operation?["operationId"])),
                    Tag = Text((operation?["tags"] as JsonArray)?.FirstOrDefault(), "API"),
                    Body = body?.ToJsonString() ?? "",
                    Parameters = parameters,
                    ExpectedStatus = successStatus == 0 ? 200 : successStatus
                });
            }
        }
        return project;
    }

    private static JsonNode? ExampleBody(JsonObject root, JsonNode? media)
    {
        if (media is not JsonObject) return null;
        if (media["example"] is { } example) return example;
        if ((media["examples"] as JsonObject)?.FirstOrDefault().Value is { } named && Resolve(root, named)?["value"] is { } value)
            return value;
        return new SchemaSample(node => Resolve(root, node)).Create(media["schema"]);
    }

    private static JsonNode? Resolve(JsonObject root, JsonNode? node)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (node is JsonObject obj && obj["$ref"] is not null)
        {
            var reference = Text(obj["$ref"]);
            if (!reference.StartsWith("#/", StringComparison.Ordinal))
                throw new InvalidDataException("External OpenAPI references are not fetched. Bundle the definition before importing.");
            if (!visited.Add(reference)) throw new InvalidDataException("Circular OpenAPI reference.");
            node = root;
            foreach (var segment in reference[2..].Split('/'))
                node = node?[Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~")];
            if (node is null) throw new InvalidDataException($"Unresolved reference: {reference}");
        }
        return node;
    }

    private static string Text(JsonNode? node, string fallback = "") => node?.ToString() ?? fallback;
}
