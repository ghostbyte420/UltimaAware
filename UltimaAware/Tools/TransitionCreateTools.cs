using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Creates one new transition rule in a new output folder.</summary>
[McpServerToolType]
internal static class TransitionCreateTools
{
    [McpServerTool]
    [Description("Creates ONE new MapCreator transition rule (2-way, 3-way or more terrains in the 3x3 HashKey) as a NEW file under XMLFacetData\\Custom\\Transitions in a new/empty output folder, plus INSTALL.md. You supply the land tile IDs and optional static IDs; nothing is guessed. Refuses an existing HashKey, unknown terrain IDs, bad tile IDs and non-empty output folders. Originals never touched. HashKey = 18 hex chars = terrain IDs NW,N,NE,W,C,E,SW,S,SE.")]
    public static string CreateTransitionXml(
        [Description("Full path to the Transitions folder (used to refuse duplicate keys).")] string transitionsFolderPath,
        [Description("Full path to Terrain.xml (every terrain ID in the key must exist).")] string terrainXmlPath,
        [Description("Full path to a new/empty output folder.")] string outputFolderPath,
        [Description("18-hex-char HashKey, e.g. 010101010F0F0F0F0F.")] string hashKey,
        [Description("Description text stored in the rule.")] string description,
        [Description("Comma list of LAND tile IDs (decimal or 0x hex), e.g. '500,501,502'.")] string mapTileIds,
        [Description("New file name without folders, e.g. 'Grass to Lava.xml'.")] string fileName,
        [Description("Optional comma list of STATIC tile IDs.")] string? staticTileIds = null,
        [Description("Optional full path to tiledata.mul; adds '<name> (texture N)' comments for each land tile.")] string? tileDataFilePath = null)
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
            comment = LandComment(tileDataFilePath);
        }

        try
        {
            var result = TransitionCreate.Create(transitionsFolderPath, terrainXmlPath, outputFolderPath, hashKey,
                description, mapTileIds, staticTileIds, fileName, comment);
            return (result.Ok ? "OK\n" : "FAILED\n") + result.Report;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "FAILED\n" + ex.Message;
        }
    }

    /// <summary>XML comment text for a land tile, or null when tiledata cannot describe it.</summary>
    internal static Func<int, string?> LandComment(string tileDataFilePath) => id =>
    {
        try
        {
            var detail = TileDataReader.GetLandDetail(tileDataFilePath, id);
            return string.Create(CultureInfo.InvariantCulture, $"{detail.Name} (texture {detail.TextureId})");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex) || ex is ArgumentException)
        {
            return null;
        }
    };
}
