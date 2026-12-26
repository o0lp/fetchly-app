using System.Globalization;
using System.Text;

namespace Fetchly.App.Core;

/// <summary>Converts between cURL command lines (POSIX shell quoting) and tests.</summary>
public static class CurlCommand
{
    private const string ShortOptionsWithValue = "XHdAebuomwF";
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "-s", "--silent", "-S", "--show-error", "-i", "--include", "-v", "--verbose", "-g", "--globoff", "--compressed",
        "-f", "--fail", "-#", "--progress-bar", "--http1.1", "--http2", "-N", "--no-buffer"
    };
    private static readonly HashSet<string> IgnoredWithValue = new(StringComparer.Ordinal)
    {
        "-o", "--output", "-w", "--write-out", "-m", "--max-time", "--connect-timeout"
    };

    /// <summary>Notes describe options that were accepted but behave differently here.</summary>
    public static ApiTest Parse(string command, out IReadOnlyList<string> notes)
    {
        var arguments = Split(command);
        if (arguments.Count == 0 || arguments[0] is not ("curl" or "curl.exe"))
            throw new InvalidDataException("Paste a command that starts with curl.");
        var warnings = new List<string>();
        var headers = new List<string>();
        var data = new List<string>();
        var form = new List<string>();
        string? method = null, url = null;
        bool query = false, head = false, json = false;

        for (var index = 1; index < arguments.Count; index++)
        {
            var option = arguments[index];
            // Split -XPOST and -sSL into their parts.
            if (option.Length > 2 && option[0] == '-' && option[1] != '-')
            {
                var rest = option[2..];
                option = option[..2];
                arguments.Insert(index + 1, ShortOptionsWithValue.Contains(option[1]) ? rest : "-" + rest);
            }
            string Value() => ++index < arguments.Count
                ? arguments[index] : throw new InvalidDataException($"cURL option {option} needs a value.");
            switch (option)
            {
                case "-X" or "--request": method = Value().ToUpperInvariant(); break;
                case "-H" or "--header": headers.Add(Value()); break;
                case "-A" or "--user-agent": headers.Add("User-Agent: " + Value()); break;
                case "-e" or "--referer": headers.Add("Referer: " + Value()); break;
                case "--url": url = Value(); break;
                case "-G" or "--get": query = true; break;
                case "-I" or "--head": head = true; break;
                case "--data-raw": data.Add(Value()); break;
                case "-d" or "--data" or "--data-ascii" or "--data-binary" or "--json":
                    json |= option == "--json";
                    var text = Value();
                    if (text.StartsWith('@')) throw new InvalidDataException("cURL data read from a file is not supported. Paste the content instead.");
                    data.Add(text);
                    break;
                case "--data-urlencode":
                    var pair = Value();
                    var equals = pair.IndexOf('=');
                    if (pair.Contains('@') && (equals < 0 || pair.IndexOf('@') < equals))
                        throw new InvalidDataException("cURL data read from a file is not supported. Paste the content instead.");
                    data.Add((equals > 0 ? pair[..(equals + 1)] : "") + Uri.EscapeDataString(pair[(equals + 1)..]));
                    break;
                case "-b" or "--cookie":
                    var cookie = Value();
                    if (!cookie.Contains('=')) throw new InvalidDataException("cURL cookie files are not supported.");
                    headers.Add("Cookie: " + cookie);
                    break;
                case "-u" or "--user":
                    headers.Add("Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Value())));
                    break;
                case "-F" or "--form" or "--form-string":
                    var field = Value();
                    var start = field.IndexOf('=') + 1;
                    if (start < 2) throw new InvalidDataException("A cURL form field needs a name and a value.");
                    if (option != "--form-string" && start < field.Length && field[start] == '<')
                        throw new InvalidDataException("cURL form values read from a file are not supported. Paste the content instead.");
                    if (option != "--form-string" && start < field.Length && field[start] == '@')
                        warnings.Add("Copy uploaded files to the project folder.");
                    form.Add(field.ReplaceLineEndings(" "));
                    break;
                case "-L" or "--location": warnings.Add("Redirects are not followed."); break;
                case "-k" or "--insecure": warnings.Add("TLS certificates are still verified."); break;
                default:
                    if (Ignored.Contains(option)) break;
                    if (IgnoredWithValue.Contains(option)) { Value(); break; }
                    if (option.StartsWith('-')) throw new InvalidDataException($"cURL option {option} is not supported.");
                    if (url is not null) throw new InvalidDataException("Paste a cURL command with a single URL.");
                    url = option;
                    break;
            }
        }
        if (url is null) throw new InvalidDataException("The cURL command has no URL.");
        if (!url.Contains("://", StringComparison.Ordinal) && !url.StartsWith("{{", StringComparison.Ordinal)) url = "http://" + url;

        var body = string.Join(json ? "" : "&", data);
        if (query && body.Length > 0)
        {
            url += (url.Contains('?') ? "&" : "?") + body;
            body = "";
        }
        if (form.Count > 0 && data.Count > 0) throw new InvalidDataException("cURL cannot combine --form with --data.");
        if (form.Count > 0) headers.RemoveAll(line => line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase));
        bool Has(string name) => headers.Any(line => line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
        if (body.Length > 0 && !Has("Content-Type"))
            headers.Add("Content-Type: " + (json ? "application/json" : "application/x-www-form-urlencoded"));
        if (json && !Has("Accept")) headers.Add("Accept: application/json");
        if (Has("Authorization") || Has("Cookie"))
            warnings.Add("Move the credentials in Headers to a private override before saving.");

        method ??= head ? "HEAD" : body.Length > 0 || form.Count > 0 ? "POST" : "GET";
        notes = warnings;
        return new ApiTest
        {
            Name = $"{method} {(Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url)}",
            Method = method,
            Url = url,
            // Content-Length is calculated when the request is sent.
            Headers = string.Join('\n', headers.Where(line => !line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))),
            Body = form.Count > 0 ? string.Join('\n', form) : JsonPreview.Indent(body),
            BodyKind = form.Count > 0 ? RequestBody.Multipart : RequestBody.Raw
        };
    }

    /// <summary>Known variables are expanded; the rest, such as private overrides, stay as {{name}}.</summary>
    public static string Format(ApiTest test, IReadOnlyDictionary<string, string> variables)
    {
        string Expand(string text) => RequestVariables.ExpandKnown(text, variables);
        var url = Expand(test.Url);
        var auth = test.Auth;
        if (auth.Kind == ApiAuth.ApiKey && auth.KeyInQuery)
            url += $"{(url.Contains('?') ? '&' : '?')}{Expand(auth.KeyName)}={Expand(auth.KeyValue)}";
        var first = test.Method == "HEAD" ? "curl --head" : $"curl --request {test.Method}";
        if (url.IndexOfAny(['{', '[']) >= 0) first += " --globoff";
        var parts = new List<string> { $"{first} {Quote(url)}" };
        var headers = Expand(test.Headers).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        switch (auth.Kind)
        {
            case ApiAuth.Bearer: headers.Add($"Authorization: Bearer {Expand(auth.Token)}"); break;
            case ApiAuth.ApiKey when !auth.KeyInQuery: headers.Add($"{Expand(auth.KeyName)}: {Expand(auth.KeyValue)}"); break;
            // The app requests this token itself, so a command needs one from elsewhere.
            case ApiAuth.ClientCredentials: headers.Add("Authorization: Bearer {{accessToken}}"); break;
        }
        if (test.Body.Length > 0 && test.BodyKind == RequestBody.Raw && !headers.Any(line => line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)))
            headers.Add("Content-Type: application/json");
        parts.AddRange(headers.Select(line => "--header " + Quote(line)));
        if (auth.Kind == ApiAuth.Basic) parts.Add("--user " + Quote($"{Expand(auth.Username)}:{Expand(auth.Password)}"));
        if (test.BodyKind == RequestBody.Raw)
        {
            if (test.Body.Length > 0) parts.Add("--data-raw " + Quote(Expand(test.Body)));
        }
        else
            foreach (var field in RequestBody.ParseFields(Expand(test.Body), test.BodyKind == RequestBody.Multipart))
                parts.Add(test.BodyKind == RequestBody.Form
                    ? "--data-urlencode " + Quote($"{field.Name}={field.Value}")
                    : field.File is null
                        ? "--form-string " + Quote($"{field.Name}={field.Value}")
                        : "--form " + Quote($"{field.Name}=@{field.File}{(field.ContentType is null ? "" : ";type=" + field.ContentType)}"));
        return string.Join(" \\\n  ", parts);
    }

    private static string Quote(string text) => "'" + text.Replace("'", "'\\''") + "'";

    private static List<string> Split(string text)
    {
        text = text.Trim().Replace("\r\n", "\n");
        var words = new List<string>();
        var word = new StringBuilder();
        var started = false;
        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (char.IsWhiteSpace(character))
            {
                if (started) words.Add(word.ToString());
                word.Clear();
                started = false;
                continue;
            }
            if (character == '\\' && i + 1 < text.Length)
            {
                if (text[++i] == '\n') continue;
                word.Append(text[i]);
            }
            else if (character == '$' && i + 1 < text.Length && text[i + 1] == '\'') i = ReadAnsi(text, i + 2, word);
            else if (character is '\'' or '"') i = ReadQuoted(text, i, word);
            else if (character is '|' or ';' or '>' or '<' or '&')
                throw new InvalidDataException("Paste one cURL command, without pipes or redirection. Quote URLs that contain &.");
            else word.Append(character);
            started = true;
        }
        if (started) words.Add(word.ToString());
        return words;
    }

    /// <summary>Reads '...' or "..." and returns the closing quote's position.</summary>
    private static int ReadQuoted(string text, int start, StringBuilder word)
    {
        var quote = text[start];
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] == quote) return i;
            if (quote == '"' && text[i] == '\\' && i + 1 < text.Length && "\"\\$`\n".Contains(text[i + 1]))
            {
                if (text[++i] != '\n') word.Append(text[i]);
            }
            else word.Append(text[i]);
        }
        throw new InvalidDataException("The cURL command has an unclosed quote.");
    }

    /// <summary>Reads the $'...' form browsers use when copying a request; returns the closing quote's position.</summary>
    private static int ReadAnsi(string text, int start, StringBuilder word)
    {
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '\'') return i;
            if (text[i] != '\\' || i + 1 >= text.Length) { word.Append(text[i]); continue; }
            var escape = text[++i];
            if (escape == 'u' && i + 4 < text.Length &&
                int.TryParse(text.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            {
                word.Append((char)code);
                i += 4;
            }
            else word.Append(escape switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => escape });
        }
        throw new InvalidDataException("The cURL command has an unclosed quote.");
    }
}
