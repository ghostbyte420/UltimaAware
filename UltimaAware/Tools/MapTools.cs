using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Reads the land tile and statics at world coordinates. Read-only.</summary>
[McpServerToolType]
internal static class MapTools
{
    private const int MaxRegionSide = 64;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Inspects one UO world coordinate on a facet: land tile ID/Z and any static items placed there. Assumes map blocks are stored in sequential order. Read-only.")]
    public static string InspectMapCoordinate(
        [Description("World X coordinate.")] int x,
        [Description("World Y coordinate.")] int y,
        [Description("Facet number: 0-5 are the defaults, higher is a custom map. Paths then come from the saved UO folder.")] int? facet = null,
        [Description("Full path to the map file (map*LegacyMUL.uop or mapN.mul). Not needed when facet is given.")] string? mapUopFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250. Not needed for facets 0-5.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8). Alternative to facetWidthBlocks.")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8). Checked against the map file.")] int facetHeightTiles = 0,
        [Description("Whether to also include static items at this tile.")] bool includeStatics = true)
    {
        if (!MapSource.TryResolve(facet, mapUopFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, includeStatics, out var source, out var error))
            return error;

        try
        {
            var info = MapCoordinateReader.GetCoordinate(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, includeStatics);

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Coordinate ({info.X}, {info.Y}): land tile 0x{info.LandTileId:X4} ({info.LandTileId}), Z={info.LandZ}");

            if (includeStatics)
            {
                if (info.Statics.Count == 0)
                {
                    sb.AppendLine("No static items at this tile.");
                }
                else
                {
                    sb.AppendLine(Invariant, $"{info.Statics.Count} static item(s):");
                    foreach (var s in info.Statics)
                        sb.AppendLine(Invariant, $"  - tile 0x{s.TileId:X4} ({s.TileId}), Z={s.Z}, hue={s.Hue}");
                }
            }

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to inspect coordinate ({x}, {y}): {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Reads land tiles, elevation and statics of a rectangle, at most 64x64 tiles per call. Read-only.")]
    public static string InspectMapRegion(
        [Description("World X of the top-left corner.")] int x,
        [Description("World Y of the top-left corner.")] int y,
        [Description("Region width in tiles (max 64).")] int width,
        [Description("Region height in tiles (max 64).")] int height,
        [Description("Facet number: 0-5 are the defaults, higher is a custom map. Paths then come from the saved UO folder.")] int? facet = null,
        [Description("Full path to the map file (map*LegacyMUL.uop or mapN.mul). Not needed when facet is given.")] string? mapUopFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250. Not needed for facets 0-5.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8). Alternative to facetWidthBlocks.")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8). Checked against the map file.")] int facetHeightTiles = 0,
        [Description("Whether to also include static items at each tile.")] bool includeStatics = true)
    {
        if (width < 1 || height < 1 || width > MaxRegionSide || height > MaxRegionSide)
            return "Width and height must each be between 1 and 64 tiles.";

        if (!MapSource.TryResolve(facet, mapUopFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, includeStatics, out var source, out var error))
            return error;

        try
        {
            var region = MapCoordinateReader.GetRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, width, height, includeStatics);

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Region ({x}, {y}) to ({x + width - 1}, {y + height - 1}): {region.Count} tile(s).");

            foreach (var info in region)
            {
                sb.Append(Invariant, $"({info.X}, {info.Y}): land 0x{info.LandTileId:X4} ({info.LandTileId}), Z={info.LandZ}");

                if (!includeStatics)
                {
                    sb.AppendLine();
                }
                else if (info.Statics.Count == 0)
                {
                    sb.AppendLine(" - no statics");
                }
                else
                {
                    sb.AppendLine(Invariant, $" - {info.Statics.Count} static(s):");
                    foreach (var s in info.Statics)
                        sb.AppendLine(Invariant, $"    - tile 0x{s.TileId:X4} ({s.TileId}), Z={s.Z}, hue={s.Hue}");
                }
            }

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to inspect region ({x}, {y}, {width}x{height}): {ex.Message}");
        }
    }
}
