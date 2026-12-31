using System.Text.Json;

namespace UltimaAware.Services;

/// <summary>
/// Remembers the last UO folder in a small JSON file under LocalApplicationData.
/// </summary>
internal static class DirectoryService
{
    // Settable so tests never overwrite the real saved folder.
    internal static string ConfigFilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UltimaAware",
        "uo-path.json");

    /// <summary>Returns the saved folder path, or null if none was ever saved.</summary>
    public static string? LoadSavedDirectory()
    {
        if (!File.Exists(ConfigFilePath))
            return null;

        var json = File.ReadAllText(ConfigFilePath);
        return JsonSerializer.Deserialize<SavedConfig>(json)?.UoDirectory;
    }

    public static void SaveDirectory(string directoryPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigFilePath)!);
        File.WriteAllText(ConfigFilePath, JsonSerializer.Serialize(new SavedConfig(directoryPath)));
    }

    private sealed record SavedConfig(string? UoDirectory);
}
