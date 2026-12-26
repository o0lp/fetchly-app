using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Fetchly.App.Core;

public static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OmitUnusedAuth } }
    };
    public const int MaximumFileSize = 10 * 1024 * 1024;

    public static async Task<ApiProject> LoadAsync(string path, CancellationToken token = default)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length > MaximumFileSize)
            throw new InvalidDataException("Project exceeds the 10 MiB size limit.");
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var version = document.RootElement.TryGetProperty(nameof(ApiProject.FormatVersion), out var format)
            ? format.GetInt32() : 1;
        if (version is < 1 or > ApiProject.CurrentFormat)
            throw new InvalidDataException($"Unsupported project format: {version}.");
        var project = document.Deserialize<ApiProject>(Options)
            ?? throw new InvalidDataException("Project is empty.");
        project.FormatVersion = version;
        Validate(project);
        if (version == 1)
        {
            if (project.Tests.Any(test => test.Checks.Count != 0))
                throw new InvalidDataException("Version 1 projects cannot contain named checks.");
        }
        project.FormatVersion = ApiProject.CurrentFormat;
        project.Folder = Path.GetDirectoryName(Path.GetFullPath(path));
        return project;
    }

    public static async Task SaveAsync(ApiProject project, string path, CancellationToken token = default)
    {
        Validate(project);
        if (project.FormatVersion == 1 && project.Tests.Any(test => test.Checks.Count != 0))
            throw new InvalidDataException("Version 1 projects cannot contain named checks.");
        project.FormatVersion = ApiProject.CurrentFormat;
        var content = JsonSerializer.SerializeToUtf8Bytes(project, Options);
        if (content.Length > MaximumFileSize)
            throw new InvalidDataException("Project exceeds the 10 MiB size limit.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, content, token);
            File.Move(temporary, path, overwrite: true);
            project.Folder = Path.GetDirectoryName(Path.GetFullPath(path));
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>Keeps project files short, so that changes are easy to review.</summary>
    private static void OmitUnusedAuth(JsonTypeInfo type)
    {
        if (type.Type != typeof(ApiAuth)) return;
        foreach (var property in type.Properties.Where(property => property.Name != nameof(ApiAuth.Kind)))
            property.ShouldSerialize = (_, value) => value is not (null or "" or false);
    }

    private static bool IsComplete(ApiAuth? auth) => auth is
    {
        Kind: not null, Token: not null, Username: not null, Password: not null, KeyName: not null, KeyValue: not null,
        TokenUrl: not null, ClientId: not null, ClientSecret: not null, Scope: not null
    };

    private static void Validate(ApiProject project)
    {
        if (project.FormatVersion is < 1 or > ApiProject.CurrentFormat)
            throw new InvalidDataException($"Unsupported project format: {project.FormatVersion}.");
        if (project.Name is null || project.BaseUrl is null || project.Tests is null ||
            project.Operations is null || project.Variables is null || project.Environments is null || !IsComplete(project.Auth) ||
            project.Environments.Any(item => item is null || item.Name is null || item.BaseUrl is null ||
                item.Variables is null || item.Variables.Any(pair => pair.Value is null)) ||
            project.Tests.Any(test => test is null || test.Name is null || test.Url is null ||
                test.Method is null || test.Headers is null || test.Body is null ||
                test.Contains is null || test.JsonPath is null || test.JsonValue is null ||
                test.BodyKind is null || test.Tags is null || test.Data is null || !IsComplete(test.Auth) || test.Captures is null || test.Checks is null || test.Checks.Any(check => check is null || check.Name is null ||
                    check.Kind is null || check.Path is null || check.Expected is null)) ||
            project.Operations.Any(operation => operation is null || operation.Path is null ||
                operation.Method is null || operation.Parameters is null || operation.Summary is null ||
                operation.Tag is null || operation.Body is null || operation.BodyKind is null || operation.ResponseSchema is null) ||
            project.Variables.Any(pair => pair.Value is null))
            throw new InvalidDataException("Project has missing or null required fields.");
        var names = project.Environments.Select(item => item.Name.Trim()).Append(ApiEnvironment.DefaultName).ToArray();
        if (names.Any(name => name.Length == 0) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
            throw new InvalidDataException($"Environments need unique names other than '{ApiEnvironment.DefaultName}'.");
    }
}
