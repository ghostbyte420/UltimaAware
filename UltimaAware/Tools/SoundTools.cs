using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Exports and searches UO sounds in soundLegacyMUL.uop. Sounds are saved as WAV files.</summary>
[McpServerToolType]
internal static class SoundTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Exports a UO sound by ID to a WAV file and returns its name, byte length and saved path.")]
    public static string ExportSound(
        [Description("Full path to soundLegacyMUL.uop.")] string soundUopFilePath,
        [Description("Sound ID to export.")] int soundId,
        [Description("Full path, or a file name without folders, ending in .wav. Empty or a bare name goes to uoaExport\\Sound.")] string? outputWavPath = null)
    {
        PathGuard.RequireFullyQualified(soundUopFilePath);

        if (!File.Exists(soundUopFilePath))
            return "File not found: " + soundUopFilePath;

        if (soundId < 0)
            return "soundId must be 0 or greater.";

        try
        {
            var path = ExportPathResolver.Resolve(outputWavPath, string.Create(Invariant, $"sound{soundId}.wav"), "Sound");
            var sound = SoundReader.GetSound(soundUopFilePath, soundId);
            if (sound is null)
                return string.Create(Invariant, $"No sound entry found for sound ID {soundId}.");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, sound.WavData);
            return string.Create(Invariant, $"Exported sound {soundId} (\"{sound.Name}\", {sound.WavData.Length} bytes) to: {path}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to export sound {soundId}: {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Searches sound names in soundLegacyMUL.uop (IDs 0 to 4095) and returns matching IDs and names.")]
    public static string SearchSounds(
        [Description("Full path to soundLegacyMUL.uop.")] string soundUopFilePath,
        [Description("Text to look for in sound names.")] string searchText)
    {
        PathGuard.RequireFullyQualified(soundUopFilePath);
        ArgumentNullException.ThrowIfNull(searchText);

        if (!File.Exists(soundUopFilePath))
            return "File not found: " + soundUopFilePath;

        try
        {
            var matches = SoundReader.SearchNames(soundUopFilePath, searchText);
            return matches.Count == 0
                ? $"No sounds found matching \"{searchText}\"."
                : string.Join(Environment.NewLine, matches.Select(m => string.Create(Invariant, $"{m.Id}: {m.Name}")));
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Failed to search sounds: " + ex.Message;
        }
    }
}
