using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Compares two maps of the same size over a region. Read-only.</summary>
[McpServerToolType]
internal static class MapDiffTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Compares two maps (flat mul or UOP, same size) over a region (max 512x512): counts and lists tiles whose land tile ID, land Z or statics differ. Both maps are given by full file paths. Read-only.")]
    public static string DiffMaps(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles.")] int width,
        [Description("Region height in tiles.")] int height,
        [Description("Full path to map A (mapN.mul or mapNLegacyMUL.uop).")] string mapAFilePath,
        [Description("Full path to map B.")] string mapBFilePath,
        [Description("Facet width in tiles (divisible by 8), the same for both maps.")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8). Optional; checked against the files.")] int facetHeightTiles = 0,
        [Description("Facet width in 8x8 blocks. Alternative to facetWidthTiles.")] int facetWidthBlocks = 0,
        [Description("Also compare statics (needs the four statics/staidx paths).")] bool compareStatics = false,
        [Description("Full path to staticsN.mul for map A.")] string? staticsAFilePath = null,
        [Description("Full path to staidxN.mul for map A.")] string? staIdxAFilePath = null,
        [Description("Full path to staticsN.mul for map B.")] string? staticsBFilePath = null,
        [Description("Full path to staidxN.mul for map B.")] string? staIdxBFilePath = null,
        [Description("Max differing tiles to list, 1 to 500 (default 50).")] int maxResults = 50)
    {
        PathGuard.RequireFullyQualified(mapAFilePath);
        PathGuard.RequireFullyQualified(mapBFilePath);

        if (MapSource.IsBadArea(width, height))
            return MapSource.AreaError;

        if (MapSource.IsBadMaxResults(maxResults))
            return MapSource.MaxResultsError;

        if (!MapSource.TryResolve(null, mapAFilePath, staticsAFilePath, staIdxAFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, compareStatics, out var a, out var error))
            return "Map A: " + error;

        if (!MapSource.TryResolve(null, mapBFilePath, staticsBFilePath, staIdxBFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, compareStatics, out var b, out error))
            return "Map B: " + error;

        try
        {
            int heightA = MapCoordinateReader.ResolveHeightBlocks(a.MapFile, a.WidthBlocks);
            int heightB = MapCoordinateReader.ResolveHeightBlocks(b.MapFile, b.WidthBlocks);
            if (heightA != heightB)
                return string.Create(Invariant, $"The maps differ in size: A is {a.WidthBlocks * 8} x {heightA * 8} tiles, B is {b.WidthBlocks * 8} x {heightB * 8} tiles.");

            var tilesA = MapCoordinateReader.EnumerateRegion(a.MapFile, a.StaticsFile, a.StaIdxFile, a.WidthBlocks, x, y, width, height, compareStatics);
            var tilesB = MapCoordinateReader.EnumerateRegion(b.MapFile, b.StaticsFile, b.StaIdxFile, b.WidthBlocks, x, y, width, height, compareStatics);

            long compared = 0, landIdDiff = 0, zDiff = 0, staticDiff = 0, tilesDiff = 0;
            var lines = new List<string>();
            foreach (var (tileA, tileB) in tilesA.Zip(tilesB))
            {
                compared++;
                var parts = new List<string>();
                if (tileA.LandTileId != tileB.LandTileId)
                {
                    landIdDiff++;
                    parts.Add(string.Create(Invariant, $"land 0x{tileA.LandTileId:X4}->0x{tileB.LandTileId:X4}"));
                }

                if (tileA.LandZ != tileB.LandZ)
                {
                    zDiff++;
                    parts.Add(string.Create(Invariant, $"Z {tileA.LandZ}->{tileB.LandZ}"));
                }

                if (compareStatics && StaticsKey(tileA) != StaticsKey(tileB))
                {
                    staticDiff++;
                    parts.Add(string.Create(Invariant, $"statics {tileA.Statics.Count}->{tileB.Statics.Count}"));
                }

                if (parts.Count == 0)
                    continue;

                tilesDiff++;
                if (lines.Count < maxResults)
                    lines.Add(string.Create(Invariant, $"({tileA.X},{tileA.Y}): {string.Join(", ", parts)}"));
            }

            string staticsNote = compareStatics ? string.Create(Invariant, $", statics {staticDiff}") : ", statics not compared";
            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Compared {compared} tiles in ({x},{y}) {width}x{height}: {tilesDiff} differ (land tile ID {landIdDiff}, land Z {zDiff}{staticsNote}).");
            foreach (var line in lines)
                sb.AppendLine(Invariant, $"  {line}");

            if (tilesDiff > lines.Count)
                sb.AppendLine(Invariant, $"  ... {tilesDiff - lines.Count} more not listed");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to diff maps: {ex.Message}";
        }
    }

    private static string StaticsKey(MapCoordinateInfo tile) =>
        string.Join(";", tile.Statics
            .OrderBy(s => s.TileId).ThenBy(s => s.Z).ThenBy(s => s.Hue)
            .Select(s => string.Create(Invariant, $"{s.TileId}:{s.Z}:{s.Hue}")));
}
