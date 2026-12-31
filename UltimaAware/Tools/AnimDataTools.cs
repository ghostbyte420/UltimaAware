using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Reads animdata.mul, the timing data of animated item tiles.</summary>
[McpServerToolType]
internal static class AnimDataTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Gets animdata.mul timing for an animated item tile (torches, water): frame count, interval, start and the relative art tile offsets.")]
    public static string GetItemAnimationData(
        [Description("Full path to animdata.mul.")] string animDataMulFilePath,
        [Description("Item tile ID (the same IDs as static art tiles).")] int itemId)
    {
        PathGuard.RequireFullyQualified(animDataMulFilePath);

        if (!File.Exists(animDataMulFilePath))
            return "File not found: " + animDataMulFilePath;

        if (itemId < 0)
            return "itemId must be 0 or greater.";

        try
        {
            var entry = AnimDataReader.GetAnimData(animDataMulFilePath, itemId);
            if (entry is null)
                return string.Create(Invariant, $"No animdata.mul entry found for item {itemId}.");

            int shown = Math.Min((int)entry.FrameCount, entry.FrameData.Length);
            var offsets = string.Join(", ", entry.FrameData.Take(shown).Select(v => v.ToString(Invariant)));

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Item {itemId}: frameCount={entry.FrameCount}, frameInterval={entry.FrameInterval}, frameStart={entry.FrameStart}, unknown={entry.Unknown}");
            sb.AppendLine(Invariant, $"Frame offsets (relative art tile deltas, first {shown}): {offsets}");
            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to read animdata for item {itemId}: {ex.Message}");
        }
    }
}
