using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Fetchly.App.Core;

/// <summary>Turns a Postman collection (format 2.0 or 2.1) into a project. Scripts are not executed or converted.</summary>
public static partial class PostmanImporter
{
    private const int MaximumDepth = 32;

    [GeneratedRegex(@"\{\{([^{}]+)\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"to\.have\.status\(\s*(\d{3})\s*\)|response\.code\)\.to\.(?:eql|equal|be\.equal)\(\s*(\d{3})\s*\)")]
    private static partial Regex ExpectedStatus();

    [GeneratedRegex(@"(?<=/):([A-Za-z_][\w.-]*)")]
    private static partial Regex PathVariable();

    internal static bool IsCollection(JsonObject root) =>
        root["info"]?["schema"] is JsonValue schema && schema.ToString().Contains("collection/v2.", StringComparison.Ordinal);

    internal static ApiProject Parse(JsonObject root)
    {
        try { return Read(root); }
        catch (InvalidOperationException ex) { throw new InvalidDataException("The Postman collection has an unexpected structure.", ex); }
    }

    private static ApiProject Read(JsonObject root)
    {
        var notes = new SortedSet<string>(StringComparer.Ordinal);
        var project = new ApiProject { Name = Text(root["info"]?["name"], "Imported collection") };
        foreach (var variable in Items(root["variable"]))
        {
            var name = Name(Text(variable["key"], Text(variable["id"])));
            if (name.Length > 0) project.Variables[name] = Convert(Text(variable["value"]), notes);
        }
        if (project.Variables.Remove("baseUrl", out var server) && server.Length > 0) project.BaseUrl = server.TrimEnd('/');
        project.Auth = Auth(root["auth"], notes) ?? new();
        if (Scripts(root).Any()) notes.Add("Scripts were not imported.");
        Add(root["item"], "", project.Auth, 0);
        if (project.Tests.Count == 0) throw new InvalidDataException("The Postman collection has no requests.");
        project.ImportNotes = [.. notes];
        return project;

        void Add(JsonNode? items, string folder, ApiAuth inherited, int depth)
        {
            if (depth > MaximumDepth) throw new InvalidDataException("The Postman collection has too many nested folders.");
            foreach (var item in Items(items))
            {
                var name = folder + Text(item["name"], "Request");
                if (item["item"] is JsonArray children)
                {
                    if (Scripts(item).Any()) notes.Add("Scripts were not imported.");
                    Add(children, name + " / ", Auth(item["auth"], notes) ?? inherited, depth + 1);
                    continue;
                }
                var test = Request(item, notes);
                if (test is null)
                {
                    notes.Add("A request without a URL was left out.");
                    continue;
                }
                test.Name = name;
                test.Tags = Regex.Replace(folder.Replace(" / ", ","), @"[^\w,.-]+", "-").Trim(',');
                // A folder can sign in differently from the workspace, which only a setting on each test can express.
                test.Auth = Auth((item["request"] as JsonObject)?["auth"], notes) ??
                    (ReferenceEquals(inherited, project.Auth) ? new() { Kind = ApiAuth.Inherit } : inherited);
                project.Tests.Add(test);
            }
        }
    }

    private static ApiTest? Request(JsonNode item, SortedSet<string> notes)
    {
        var request = item["request"];
        // A request can be only its URL.
        var url = request is JsonValue ? Text(request) : request?["url"] is JsonObject parts ? Url(parts) : Text(request?["url"]);
        if (url.Length == 0) return null;
        foreach (var variable in Items(request is JsonObject && request["url"] is JsonObject ? request["url"]!["variable"] : null))
            if (Text(variable["value"]) is { Length: > 0 } value)
                url = Regex.Replace(url, $"(?<=/):{Regex.Escape(Text(variable["key"]))}(?=[/?#]|$)", value.Replace("$", "$$"));
        url = PathVariable().Replace(url, "{{$1}}");
        if (!url.Contains("://", StringComparison.Ordinal) && !url.StartsWith("{{", StringComparison.Ordinal)) url = "http://" + url;
        var test = new ApiTest { Url = Convert(url, notes), Method = (request is JsonObject ? Text(request["method"], "GET") : "GET").ToUpperInvariant() };
        if (request is JsonObject)
        {
            var headers = request["header"] is JsonArray list
                ? Enabled(list).Select(header => $"{Text(header["key"])}: {Text(header["value"])}")
                : Text(request["header"]).Split('\n');
            test.Headers = Convert(string.Join('\n', headers.Where(line => line.Trim().Length > 1)), notes);
            Body(test, request["body"], notes);
        }
        var scripts = string.Join('\n', Scripts(item));
        if (ExpectedStatus().Match(scripts) is { Success: true } status)
            test.ExpectedStatus = int.Parse(status.Groups[status.Groups[1].Success ? 1 : 2].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (scripts.Trim().Length > 0) notes.Add("Scripts were not imported.");
        return test;
    }

    private static string Url(JsonObject url)
    {
        if (Text(url["raw"]) is { Length: > 0 } raw)
        {
            // The raw text still lists query parameters that are switched off.
            if (!Items(url["query"]).Any(IsDisabled)) return raw;
            var query = string.Join('&', Enabled(url["query"]).Select(pair => $"{Text(pair["key"])}={Text(pair["value"])}"));
            return raw.Split('?')[0] + (query.Length > 0 ? "?" + query : "");
        }
        static string Join(JsonNode? node, char separator) => node is JsonArray list ? string.Join(separator, list.Select(part => Text(part))) : Text(node);
        var host = Join(url["host"], '.');
        return host.Length == 0 ? "" : $"{(Text(url["protocol"]) is { Length: > 0 } protocol ? protocol + "://" : "")}{host}/{Join(url["path"], '/')}";
    }

    private static void Body(ApiTest test, JsonNode? body, SortedSet<string> notes)
    {
        if (body is not JsonObject || IsDisabled(body)) return;
        string Fields(JsonNode? list, bool files) => string.Join('\n', Enabled(list).Select(field =>
        {
            var value = Text(field["value"]);
            if (value.Contains('\n')) notes.Add("Check form fields that had several lines. A field is limited to one line.");
            if (!files || Text(field["type"]) != "file") return $"{Text(field["key"])}={value.ReplaceLineEndings(" ")}";
            notes.Add("Copy uploaded files to the project folder.");
            var source = field["src"] is JsonArray sources ? Text(sources.FirstOrDefault()) : Text(field["src"]);
            return $"{Text(field["key"])}=@{source.Replace('\\', '/').Split('/')[^1]}";
        }));
        switch (Text(body["mode"]))
        {
            case "raw":
                test.Body = JsonPreview.Indent(Text(body["raw"]));
                var language = Text(body["options"]?["raw"]?["language"]);
                if (!test.HasHeader("Content-Type") && language is "text" or "xml" or "html")
                    test.Headers = $"{test.Headers}\nContent-Type: {(language == "xml" ? "application/xml" : "text/" + (language == "html" ? "html" : "plain"))}".Trim();
                break;
            case "urlencoded":
                test.BodyKind = RequestBody.Form;
                test.Body = Fields(body["urlencoded"], false);
                break;
            case "formdata":
                test.BodyKind = RequestBody.Multipart;
                test.Body = Fields(body["formdata"], true);
                test.Headers = string.Join('\n', test.Headers.Split('\n').Where(line => !line.StartsWith("Content-Type", StringComparison.OrdinalIgnoreCase)));
                break;
            case "graphql":
                var variables = Text(body["graphql"]?["variables"]);
                JsonNode? parsed = null;
                try { parsed = variables.Trim().Length > 0 ? JsonNode.Parse(variables) : null; }
                catch (System.Text.Json.JsonException) { notes.Add("Check the variables of GraphQL requests."); }
                test.Body = JsonPreview.Indent(new JsonObject { ["query"] = Text(body["graphql"]?["query"]), ["variables"] = parsed }.ToJsonString());
                break;
            case "": break;
            default: notes.Add("Some request bodies have a type that is not supported and were left empty."); break;
        }
        test.Body = Convert(test.Body, notes);
    }

    private static ApiAuth? Auth(JsonNode? auth, SortedSet<string> notes)
    {
        if (auth is not JsonObject) return null;
        var kind = Text(auth["type"]);
        // Format 2.1 lists the values, and format 2.0 uses an object.
        string Value(string name) => Convert(auth[kind] is JsonArray list
            ? Text(Items(list).FirstOrDefault(item => Text(item["key"]) == name)?["value"]) : Text((auth[kind] as JsonObject)?[name]), notes);
        // Projects are plain text, so a password from the collection is replaced by a variable.
        string Secret(string value, string variable)
        {
            if (value.StartsWith("{{", StringComparison.Ordinal) && value.EndsWith("}}", StringComparison.Ordinal)) return value;
            if (value.Length > 0) notes.Add($"A saved credential was replaced. Set {variable} as a private override.");
            return "{{" + variable + "}}";
        }
        switch (kind)
        {
            case "noauth": return new();
            case "bearer": return new() { Kind = ApiAuth.Bearer, Token = Secret(Value("token"), "token") };
            case "basic": return new() { Kind = ApiAuth.Basic, Username = Value("username"), Password = Secret(Value("password"), "password") };
            case "apikey":
                return new() { Kind = ApiAuth.ApiKey, KeyName = Value("key"), KeyValue = Secret(Value("value"), "apiKey"), KeyInQuery = Value("in") == "query" };
            case "oauth2" when Value("grant_type") == "client_credentials":
                return new()
                {
                    Kind = ApiAuth.ClientCredentials, TokenUrl = Value("accessTokenUrl"), ClientId = Value("clientId"),
                    ClientSecret = Secret(Value("clientSecret"), "clientSecret"), Scope = Value("scope"),
                    CredentialsInBody = Value("client_authentication") == "body"
                };
            default:
                notes.Add($"The '{kind}' sign-in is not supported. Set the auth of those requests again.");
                return new();
        }
    }

    /// <summary>Renames variables that contain characters which names do not allow here.</summary>
    private static string Convert(string text, SortedSet<string> notes) => Placeholder().Replace(text, match =>
    {
        var name = match.Groups[1].Value.Trim();
        if (name.StartsWith('$'))
        {
            if (name is "$guid" or "$timestamp" or "$isoTimestamp" or "$randomInt") return "{{" + name + "}}";
            if (name == "$randomUUID") return "{{$guid}}";
            notes.Add($"The generated value {name} is not supported. Replace it.");
            return "{{" + Name(name[1..]) + "}}";
        }
        return "{{" + Name(name) + "}}";
    });

    private static string Name(string name)
    {
        name = Regex.Replace(name.Trim(), "[^A-Za-z0-9_]", "_");
        return name.Length > 0 && char.IsAsciiDigit(name[0]) ? "_" + name : name;
    }

    private static IEnumerable<string> Scripts(JsonNode item) => Items(item["event"]).Select(entry => entry["script"]?["exec"])
        .Select(code => code is JsonArray lines ? string.Join('\n', lines.Select(line => Text(line))) : Text(code)).Where(code => code.Trim().Length > 0);

    private static IEnumerable<JsonNode> Items(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();
    private static IEnumerable<JsonNode> Enabled(JsonNode? node) => Items(node).Where(item => !IsDisabled(item));
    private static bool IsDisabled(JsonNode node) => node["disabled"]?.ToString() == "true";
    private static string Text(JsonNode? node, string fallback = "") => node is JsonValue value && value.ToString() is { Length: > 0 } text ? text : fallback;
}
