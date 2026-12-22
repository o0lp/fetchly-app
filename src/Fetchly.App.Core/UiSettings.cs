using System.Text.Json;

namespace Fetchly.App.Core;

/// <summary>Per-user appearance preferences. Never part of a shared project file.</summary>
public sealed class UiSettings
{
    public string Theme { get; set; } = "";

    // DoNotVerify: otherwise a missing ~/.config yields "" and the file would land in the working directory.
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Fetchly", "settings.json");

    public static UiSettings Load(string path)
    {
        try { return JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(this));
    }
}
