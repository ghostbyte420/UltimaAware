using System.ComponentModel;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Conservative repair of MapCreator transition XML into a new output folder.</summary>
[McpServerToolType]
internal static class TransitionRepairTools
{
    [McpServerTool]
    [Description("Conservatively repairs MapCreator transition XML into a NEW output folder (originals never touched). Drops malformed/later-duplicate keys, trims out-of-range tile refs, reports unknown terrain IDs, and adds missing keys ONLY from the fills you supply. Writes XMLFacetData\\Custom\\Transitions plus REPORT.md and INSTALL.md. Output folder must be empty or new.")]
    public static string RepairTransitionXml(
        [Description("Full path to the Transitions folder.")] string transitionsFolderPath,
        [Description("Full path to Terrain.xml.")] string terrainXmlPath,
        [Description("Full path to a new/empty output folder.")] string outputFolderPath,
        [Description("Optional fills, one per line: HashKey|Description|mapTileIds(comma)|staticIds(comma, optional). Never auto-picked.")] string? fills = null,
        [Description("Optional full path to tiledata.mul; adds '<name> (texture N)' comments to written entries.")] string? tileDataFilePath = null)
    {
        PathGuard.RequireFullyQualified(transitionsFolderPath);
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(outputFolderPath);
        Func<int, string?>? comment = null;
        if (!string.IsNullOrWhiteSpace(tileDataFilePath))
        {
            PathGuard.RequireFullyQualified(tileDataFilePath);
            if (!File.Exists(tileDataFilePath))
                return "FAILED\ntiledata.mul not found: " + tileDataFilePath;
            comment = TransitionCreateTools.LandComment(tileDataFilePath);
        }

        var lines = (fills ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try
        {
            var result = TransitionRepair.Run(transitionsFolderPath, terrainXmlPath, outputFolderPath, lines, comment);
            return (result.Ok ? "OK\n" : "FAILED\n") + result.Report;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "FAILED\n" + ex.Message;
        }
    }
}
