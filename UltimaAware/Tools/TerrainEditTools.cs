using System.ComponentModel;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Adds a terrain type to a copy of MapCreator's Terrain.xml.</summary>
[McpServerToolType]
internal static class TerrainEditTools
{
    [McpServerTool]
    [Description("Adds ONE terrain type to a COPY of MapCreator's Terrain.xml (original never touched). Writes XMLFacetData\\Custom\\Terrain.xml plus INSTALL.md into a new/empty folder. Refuses duplicate IDs, duplicate colours, ID 254 (compiler hardcodes it) and bad TileIDs. Pass id=-1 to take the lowest free ID.")]
    public static string CreateTerrainType(
        [Description("Full path to the current Terrain.xml.")] string terrainXmlPath,
        [Description("Full path to a new/empty output folder.")] string outputFolderPath,
        [Description("Terrain display name.")] string name,
        [Description("Land TileID (0-16383) painted for this terrain.")] int tileId,
        [Description("Terrain.bmp palette colour: red 0-255.")] int r,
        [Description("Green 0-255.")] int g,
        [Description("Blue 0-255.")] int b,
        [Description("Terrain ID 0-255 (not 254), or -1 for the lowest free ID.")] int id = -1,
        [Description("Base altitude value 0-255 (existing entries use 24, 88 or 216).")] int baseValue = 88,
        [Description("True if MapCreator should pick random tile variants.")] bool random = false)
    {
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(outputFolderPath);
        try
        {
            var result = TerrainEdit.AddTerrain(terrainXmlPath, outputFolderPath, name, id, tileId, r, g, b, baseValue, random);
            return (result.Ok ? "OK\n" : "FAILED\n") + result.Report;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "FAILED\n" + ex.Message;
        }
    }
}
