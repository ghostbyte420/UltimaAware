using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Top-down PNG export of a map region, one pixel per tile. Game files are only read.</summary>
[McpServerToolType]
internal static class MapExportTools
{
    private const int MaxSide = 1024;
    private const int ChunkSize = 64;
    private const int StaticArtOffset = 0x4000;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Exports a map region (max 1024x1024 tiles) to a PNG, one pixel per tile, using radarcol.mul colors: the land tile, or the highest static of the tile when includeStatics is true. Writes only the PNG.")]
    public static string ExportMapRegionPng(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles (max 1024).")] int width,
        [Description("Region height in tiles (max 1024).")] int height,
        [Description("Full path to radarcol.mul.")] string radarColFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0,
        [Description("Draw the highest static of each tile over the land color.")] bool includeStatics = true,
        [Description("Full .png path, or a bare file name for uoaExport\\Map. Default map_<x>_<y>_<w>x<h>.png.")] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(radarColFilePath);

        if (width < 1 || height < 1 || width > MaxSide || height > MaxSide)
            return "Region must be positive and at most 1024x1024 tiles.";

        if (x < 0 || y < 0)
            return "x and y must be 0 or greater.";

        if (!File.Exists(radarColFilePath))
            return "radarcol.mul not found: " + radarColFilePath;

        if (!MapSource.TryResolve(facet, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, includeStatics, out var source, out var error))
            return error;

        var path = ExportPathResolver.Resolve(outputPngPath, string.Create(Invariant, $"map_{x}_{y}_{width}x{height}.png"), "Map");

        try
        {
            int mapWidth = source.WidthBlocks * 8;
            int mapHeight = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, source.WidthBlocks) * 8;
            if (x > mapWidth - width || y > mapHeight - height)
                return string.Create(Invariant, $"Region is outside the map: valid X 0-{mapWidth - 1}, Y 0-{mapHeight - 1}.");

            var radar = File.ReadAllBytes(radarColFilePath);
            var rgba = new byte[width * height * 4];
            for (int top = y; top < y + height; top += ChunkSize)
            {
                for (int left = x; left < x + width; left += ChunkSize)
                {
                    var tiles = MapCoordinateReader.GetRegion(
                        source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks,
                        left, top, Math.Min(ChunkSize, x + width - left), Math.Min(ChunkSize, y + height - top), includeStatics);

                    foreach (var tile in tiles)
                    {
                        int offset = ((tile.Y - y) * width + (tile.X - x)) * 4;
                        (rgba[offset], rgba[offset + 1], rgba[offset + 2]) = ColorOf(tile, radar);
                        rgba[offset + 3] = 255;
                    }
                }
            }

            PngImageWriter.SaveRgbaAsPng(rgba, width, height, path);
            var layers = includeStatics ? "land + statics" : "land only";
            return string.Create(Invariant, $"Saved {width}x{height} PNG ({layers}): {path}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to export the map region: {ex.Message}";
        }
    }

    // The highest static wins (a later one on a tie); a color missing from radarcol falls back to the land.
    private static (byte R, byte G, byte B) ColorOf(MapCoordinateInfo tile, byte[] radar)
    {
        int entries = radar.Length / 2;
        int index = tile.LandTileId;
        if (tile.Statics.Count > 0)
        {
            var highest = tile.Statics[0];
            foreach (var item in tile.Statics)
            {
                if (item.Z >= highest.Z)
                    highest = item;
            }

            index = StaticArtOffset + highest.TileId;
        }

        if (index >= entries)
            index = tile.LandTileId;

        return index < entries ? Rgb555.ToRgb888(BitConverter.ToUInt16(radar, index * 2)) : ((byte)0, (byte)0, (byte)0);
    }
}
