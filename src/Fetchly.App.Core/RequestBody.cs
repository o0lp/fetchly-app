using System.Net.Http.Headers;
using System.Text;

namespace Fetchly.App.Core;

/// <summary>Builds the content of a request from the body text and type of a test.</summary>
public static class RequestBody
{
    public const string Raw = "JSON or text";
    public const string Form = "Form";
    public const string Multipart = "Multipart form";
    public static readonly string[] Kinds = [Raw, Form, Multipart];
    private const int MaximumFileSize = 50 * 1024 * 1024;

    /// <summary>A form field. File is set for an upload, written as "name=@path;type=media/type".</summary>
    public sealed record Field(string Name, string Value, string? File = null, string? ContentType = null);

    /// <summary>Reads one name=value field per line. A name can repeat.</summary>
    public static IReadOnlyList<Field> ParseFields(string text, bool files)
    {
        var fields = new List<Field>();
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var split = line.IndexOf('=');
            if (split <= 0) throw new InvalidDataException("Use one name=value form field per line.");
            var (name, value) = (line[..split].Trim(), line[(split + 1)..].Trim());
            if (!files || !value.StartsWith('@'))
            {
                fields.Add(new(name, value));
                continue;
            }
            var type = value.LastIndexOf(";type=", StringComparison.OrdinalIgnoreCase);
            fields.Add(type < 0
                ? new(name, "", value[1..].Trim())
                : new(name, "", value[1..type].Trim(), value[(type + 6)..].Trim()));
        }
        return fields;
    }

    internal static HttpContent? Create(ApiTest test, string body)
    {
        if (body.Length == 0) return null;
        switch (test.BodyKind)
        {
            case Raw: return new StringContent(body, Encoding.UTF8, "application/json");
            case Form:
                return new FormUrlEncodedContent(ParseFields(body, false).Select(field => KeyValuePair.Create(field.Name, field.Value)));
            case Multipart:
                var content = new MultipartFormDataContent();
                try
                {
                    foreach (var field in ParseFields(body, true))
                    {
                        if (field.File is null)
                        {
                            content.Add(new StringContent(field.Value), Quote(field.Name));
                            continue;
                        }
                        var path = FindFile(test.Folder, field.File);
                        var file = new ByteArrayContent(File.ReadAllBytes(path));
                        if (!MediaTypeHeaderValue.TryParse(field.ContentType ?? "application/octet-stream", out var type))
                            throw new InvalidDataException($"'{field.ContentType}' is not a media type.");
                        file.Headers.ContentType = type;
                        content.Add(file, Quote(field.Name), Quote(Path.GetFileName(path)));
                    }
                    return content;
                }
                catch
                {
                    content.Dispose();
                    throw;
                }
            default: throw new InvalidDataException($"Unknown body type: {test.BodyKind}.");
        }
    }

    // A project can come from someone else, so it may only upload files that were shared along with it.
    private static string FindFile(string? folder, string file)
    {
        if (folder is null) throw new InvalidDataException("Save the project first. Uploaded files are found relative to its folder.");
        var root = Path.GetFullPath(folder);
        var path = Path.GetFullPath(Path.Combine(root, file));
        if (!IsInside(root, path)) throw new InvalidDataException($"File '{file}' must be inside the project folder.");
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidDataException($"File '{file}' was not found in the project folder.");
        for (FileSystemInfo? item = info; item is not null && IsInside(root, item.FullName);
             item = Path.GetDirectoryName(item.FullName) is { } parent ? new DirectoryInfo(parent) : null)
            if (item.LinkTarget is not null)
                throw new InvalidDataException($"File '{file}' is reached through a link, which is not supported.");
        if (info.Length > MaximumFileSize) throw new InvalidDataException($"File '{file}' exceeds the 50 MiB limit.");
        return path;
    }

    private static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != "." && relative != ".." && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string Quote(string text) => $"\"{text.Replace("\"", "%22").Replace("\r", "").Replace("\n", "")}\"";
}
