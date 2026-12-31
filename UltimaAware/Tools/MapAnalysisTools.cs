using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Tile usage search and coordinate conversion. Read-only.</summary>
[McpServerToolType]
internal static class MapAnalysisTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Finds every place a land tile ID and/or static tile ID is used in a map region (max area 512x512). Gives counts and coordinates, row by row. Read-only.")]
    public static string FindTileUsage(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles.")] int width,
        [Description("Region height in tiles.")] int height,
        [Description("Land tile ID to find (-1 = ignore).")] int landTileId = -1,
        [Description("Static tile ID to find (-1 = ignore).")] int staticTileId = -1,
        [Description("Max coordinates to list, 1 to 500 (default 100).")] int maxResults = 100,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to the map file. Not needed when facet is given.")] string? mapUopFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0)
    {
        if (landTileId < 0 && staticTileId < 0)
            return "Give landTileId and/or staticTileId.";

        if (MapSource.IsBadArea(width, height))
            return MapSource.AreaError;

        if (MapSource.IsBadMaxResults(maxResults))
            return MapSource.MaxResultsError;

        bool needStatics = staticTileId >= 0;
        if (!MapSource.TryResolve(facet, mapUopFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, needStatics, out var source, out var error))
            return error;

        try
        {
            int landCount = 0, staticCount = 0;
            var hits = new List<string>();
            foreach (var t in MapCoordinateReader.EnumerateRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, width, height, needStatics))
            {
                if (landTileId >= 0 && t.LandTileId == landTileId)
                {
                    landCount++;
                    if (hits.Count < maxResults)
                        hits.Add(string.Create(Invariant, $"land ({t.X},{t.Y}) Z={t.LandZ}"));
                }

                foreach (var s in t.Statics)
                {
                    if (s.TileId != staticTileId)
                        continue;

                    staticCount++;
                    if (hits.Count < maxResults)
                        hits.Add(string.Create(Invariant, $"static ({t.X},{t.Y}) Z={s.Z} hue={s.Hue}"));
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Region ({x},{y}) {width}x{height}: land matches={landCount}, static matches={staticCount}");
            foreach (var hit in hits)
                sb.AppendLine(Invariant, $"  {hit}");

            if (landCount + staticCount > hits.Count)
                sb.AppendLine(Invariant, $"  ... {landCount + staticCount - hits.Count} more not listed");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to search tile usage: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Converts a tile coordinate to block, tile-in-block, paint-program pixel and flat-file byte offsets. The block index needs the facet height, so give a facet or the width with a map file. Read-only.")]
    public static string ConvertCoordinate(
        [Description("World X (tile = pixel).")] int x,
        [Description("World Y (tile = pixel).")] int y,
        [Description("Facet number (0-5 defaults, higher = custom map). Optional.")] int? facet = null,
        [Description("Full path to the map file (used to work out the height). Optional.")] string? mapUopFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250. Optional.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8). Optional.")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8). Optional.")] int facetHeightTiles = 0)
    {
        if (x < 0 || y < 0)
            return "X and Y must be 0 or more.";

        int blockX = x / 8, blockY = y / 8, tileX = x % 8, tileY = y % 8;
        var sb = new StringBuilder();
        sb.AppendLine(Invariant, $"Tile ({x},{y}) = paint pixel ({x},{y}); block ({blockX},{blockY}); tile in block ({tileX},{tileY}) = index {tileY * 8 + tileX}");

        if (!facet.HasValue && string.IsNullOrWhiteSpace(mapUopFilePath) && facetWidthBlocks == 0 && facetWidthTiles == 0)
            return sb.ToString();

        if (!MapSource.TryResolve(facet, mapUopFilePath, null, null, facetWidthBlocks, facetWidthTiles, facetHeightTiles, false, out var source, out var error))
            return error;

        try
        {
            int widthBlocks = source.WidthBlocks;
            int heightBlocks = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, widthBlocks);
            if (blockX >= widthBlocks || blockY >= heightBlocks)
                return string.Create(Invariant, $"Outside the facet ({widthBlocks * 8} x {heightBlocks * 8} tiles).");

            long block = (long)blockX * heightBlocks + blockY;
            sb.AppendLine(Invariant, $"Facet {widthBlocks * 8} x {heightBlocks * 8} tiles ({widthBlocks} x {heightBlocks} blocks). Block index = {block} (column-major).");
            sb.AppendLine(Invariant, $"Flat .mul byte offset: block start {block * 196}, this tile {block * 196 + 4 + (tileY * 8 + tileX) * 3}");
            sb.AppendLine("UOP files: the offset is inside the decompressed entry, not the file.");
            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to convert: {ex.Message}";
        }
    }
}
