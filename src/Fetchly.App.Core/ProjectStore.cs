using System.Text.Json;

namespace Fetchly.App.Core;

public static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public const int MaximumFileSize = 10 * 1024 * 1024;

    public static async Task<ApiProject> LoadAsync(string path, CancellationToken token = default)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length > MaximumFileSize)
            throw new InvalidDataException("Project exceeds the 10 MiB size limit.");
        var project = await JsonSerializer.DeserializeAsync<ApiProject>(stream, Options, token)
            ?? throw new InvalidDataException("Project is empty.");
        Validate(project);
        return project;
    }

    public static async Task SaveAsync(ApiProject project, string path, CancellationToken token = default)
    {
        Validate(project);
        var content = JsonSerializer.SerializeToUtf8Bytes(project, Options);
        if (content.Length > MaximumFileSize)
            throw new InvalidDataException("Project exceeds the 10 MiB size limit.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, content, token);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void Validate(ApiProject project)
    {
        if (project.FormatVersion != 1)
            throw new InvalidDataException($"Unsupported project format: {project.FormatVersion}.");
        if (project.Name is null || project.BaseUrl is null || project.Tests is null ||
            project.Operations is null || project.Variables is null ||
            project.Tests.Any(test => test is null || test.Name is null || test.Url is null ||
                test.Method is null || test.Headers is null || test.Body is null ||
                test.Contains is null || test.JsonPath is null || test.JsonValue is null) ||
            project.Operations.Any(operation => operation is null || operation.Path is null ||
                operation.Method is null || operation.Parameters is null || operation.Summary is null ||
                operation.Tag is null || operation.Body is null) ||
            project.Variables.Any(pair => pair.Value is null))
            throw new InvalidDataException("Project has missing or null required fields.");
    }
}
