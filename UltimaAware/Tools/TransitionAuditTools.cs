using System.ComponentModel;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Read-only audit of MapCreator transition XML.</summary>
[McpServerToolType]
internal static class TransitionAuditTools
{
    [McpServerTool]
    [Description("Read-only audit of MapCreator transition XML against Terrain.xml: marks each file KEEP, REDO or DELETE-CANDIDATE, lists terrain IDs missing from Terrain.xml, rules without MapTiles and duplicate keys. Writes AUDIT.md into a new or empty folder; never edits or deletes XML.")]
    public static string AuditTransitionXml(
        [Description("Full path to the Transitions folder.")] string transitionsFolderPath,
        [Description("Full path to Terrain.xml.")] string terrainXmlPath,
        [Description("Full path to a new or empty output folder.")] string outputFolderPath)
    {
        PathGuard.RequireFullyQualified(transitionsFolderPath);
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(outputFolderPath);
        try
        {
            var result = TransitionAudit.Run(transitionsFolderPath, terrainXmlPath, outputFolderPath);
            return (result.Ok ? "OK\n" : "FAILED\n") + result.Report;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "FAILED\n" + ex.Message;
        }
    }
}
