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
        if (PostmanImporter.IsCollection(root)) return PostmanImporter.Parse(root);
        var swagger = Text(root["swagger"]) == "2.0";
        var version = Text(root["openapi"]);
        if (!swagger && !(version.StartsWith("3.0.", StringComparison.Ordinal) || version.StartsWith("3.1.", StringComparison.Ordinal)))
            throw new InvalidDataException("Supported files: OpenAPI 3.0.x and 3.1.x, Swagger 2.0, and Postman collections 2.0 and 2.1.");
        if (root["paths"] is not JsonObject paths)
            throw new InvalidDataException("OpenAPI definition has no paths object.");
        if (root["servers"] is not null && root["servers"] is not JsonArray)
            throw new InvalidDataException("OpenAPI servers must be an array.");
        var server = swagger ? SwaggerServer(root, source) : Text((root["servers"] as JsonArray)?.FirstOrDefault()?["url"]);
        if ((root["servers"] as JsonArray)?.FirstOrDefault()?["variables"] is JsonObject serverVariables)
            foreach (var (name, variable) in serverVariables)
                if (variable?["default"] is { } value) server = server.Replace("{" + name + "}", Text(value), StringComparison.Ordinal);
        if (server.Contains('{'))
            throw new InvalidDataException("Resolve OpenAPI server variables before importing.");
        if (server.Length == 0) server = source?.GetLeftPart(UriPartial.Authority) ?? "https://api.example.com";
        if (source is not null && Uri.TryCreate(source, server, out var resolved)) server = resolved.AbsoluteUri;
        RequireHttpUrl(server);
        var project = new ApiProject { Name = Text(root["info"]?["title"], "Imported API"), BaseUrl = server.TrimEnd('/') };
        var bundle = new SchemaBundle(root);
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
                var (body, bodyKind) = swagger ? SwaggerBody(root, entries, operation!) : Body(root, operation!);
                var successStatus = (operation?["responses"] as JsonObject)?.Select(pair =>
                    int.TryParse(pair.Key, out var code) && code is >= 200 and <= 299 ? code : 0)
                    .Where(code => code > 0).OrderBy(code => code).FirstOrDefault() ?? 0;
                project.Operations.Add(new ApiOperation
                {
                    Method = method.ToUpperInvariant(),
                    Path = path,
                    Summary = Text(operation?["summary"], Text(operation?["operationId"])),
                    Tag = Text((operation?["tags"] as JsonArray)?.FirstOrDefault(), "API"),
                    Body = body,
                    BodyKind = bodyKind,
                    Parameters = parameters,
                    ResponseSchema = bundle.Create(ResponseSchema(root, operation!, successStatus, swagger)),
                    ExpectedStatus = successStatus == 0 ? 200 : successStatus
                });
            }
        }
        return project;
    }

    private static string SwaggerServer(JsonObject root, Uri? source)
    {
        var host = Text(root["host"], source?.Authority ?? "api.example.com");
        var schemes = (root["schemes"] as JsonArray ?? []).Select(item => Text(item)).ToArray();
        var scheme = schemes.Contains("https") ? "https" : schemes.FirstOrDefault(source?.Scheme ?? "https");
        return $"{scheme}://{host}{Text(root["basePath"])}";
    }

    private static (string Body, string Kind) Body(JsonObject root, JsonNode operation)
    {
        var content = Resolve(root, operation["requestBody"])?["content"] as JsonObject;
        if (Json(content) is { } json) return (ExampleBody(root, json)?.ToJsonString() ?? "", RequestBody.Raw);
        foreach (var (type, kind) in new[] { ("application/x-www-form-urlencoded", RequestBody.Form), ("multipart/form-data", RequestBody.Multipart) })
            if (content?[type] is { } form)
            {
                var files = (Resolve(root, form["schema"])?["properties"] as JsonObject ?? [])
                    .Where(pair => IsFile(Resolve(root, pair.Value))).Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
                return (Fields((ExampleBody(root, form) as JsonObject ?? []).Where(pair => !files.Contains(pair.Key))
                    .Select(pair => (pair.Key, pair.Value is JsonValue ? Text(pair.Value) : pair.Value?.ToJsonString() ?? ""))
                    .Concat(files.Select(name => (name, "@file")))), kind);
            }
        return ("", RequestBody.Raw);
    }

    private static (string Body, string Kind) SwaggerBody(JsonObject root, JsonObject path, JsonNode operation)
    {
        var parameters = new[] { path["parameters"], operation["parameters"] }.OfType<JsonArray>().SelectMany(list => list)
            .Select(item => Resolve(root, item)).ToArray();
        if (parameters.LastOrDefault(item => Text(item?["in"]) == "body") is { } body)
            return (ExampleBody(root, body)?.ToJsonString() ?? "", RequestBody.Raw);
        var fields = parameters.Where(item => Text(item?["in"]) == "formData").ToArray();
        if (fields.Length == 0) return ("", RequestBody.Raw);
        var consumes = (operation["consumes"] ?? root["consumes"]) as JsonArray;
        var multipart = fields.Any(field => Text(field?["type"]) == "file") || consumes?.Any(item => Text(item) == "multipart/form-data") == true;
        return (Fields(fields.Select(field => (Text(field?["name"]), Text(field?["type"]) == "file" ? "@file"
            : Text(new SchemaSample(node => Resolve(root, node)).Create(field))))), multipart ? RequestBody.Multipart : RequestBody.Form);
    }

    private static string Fields(IEnumerable<(string Name, string Value)> fields) =>
        string.Join('\n', fields.Select(field => $"{field.Name}={field.Value.ReplaceLineEndings(" ")}"));

    private static bool IsFile(JsonNode? schema) => Text(schema?["format"]) == "binary" || schema?["contentMediaType"] is not null;

    private static JsonNode? ResponseSchema(JsonObject root, JsonNode operation, int status, bool swagger)
    {
        if (status == 0) return null;
        JsonNode? response;
        try { response = Resolve(root, operation["responses"]?[status.ToString(System.Globalization.CultureInfo.InvariantCulture)]); }
        catch (InvalidDataException) { return null; }
        return swagger ? response?["schema"] : Json(response?["content"] as JsonObject)?["schema"];
    }

    /// <summary>The JSON entry of a content map, such as application/json or application/problem+json.</summary>
    private static JsonNode? Json(JsonObject? content) => content?["application/json"] ?? content?.FirstOrDefault(pair =>
    {
        var type = pair.Key.Split(';')[0].Trim();
        return type.Equals("application/json", StringComparison.OrdinalIgnoreCase) || type.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }).Value;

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
