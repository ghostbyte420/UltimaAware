using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Rebuilds the world map image of the uoAvox client's WorldMapGump: radarcol land, drawable and
/// hued statics, Z shading and a transparent 1 px border. Game files are only read.
/// </summary>
[McpServerToolType]
internal static class WorldMapExportTools
{
    private const int Padding = 2;
    private const int HueGroupSize = 708; // 4 byte header + 8 entries of 88 bytes

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool(Name = "export_client_world_map")]
    [Description("Exports a whole facet as the PNG the uoAvox client's world map shows: radarcol land, drawable and hued statics, Z shading and a 1 px transparent border. Writes only the PNG. Large maps take a while.")]
    public static string ExportClientWorldMap(
        [Description("Full path to radarcol.mul.")] string radarColFilePath,
        [Description("Full path to hues.mul.")] string huesFilePath,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0,
        [Description("Full .png path, or a bare file name for uoaExport\\Map. Default clientworldmap.png.")] string? outputPngPath = null)
    {
        string[] dataFiles = [radarColFilePath, huesFilePath, tileDataFilePath];
        foreach (var file in dataFiles)
            PathGuard.RequireFullyQualified(file);

        foreach (var file in dataFiles)
        {
            if (!File.Exists(file))
                return "File not found: " + file;
        }

        if (!MapSource.TryResolve(facet, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, true, out var source, out var error))
            return error;

        var path = ExportPathResolver.Resolve(outputPngPath, "clientworldmap.png", "Map");

        try
        {
            int mapWidth = source.WidthBlocks * 8;
            int mapHeight = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, source.WidthBlocks) * 8;
            int width = mapWidth + Padding;
            int height = mapHeight + Padding;
            PngImageWriter.RequirePixelLimit(width, height);

            var hues = File.ReadAllBytes(huesFilePath);
            if (hues.Length == 0 || hues.Length % HueGroupSize != 0)
                return "hues.mul is damaged: its size is not a whole number of 708-byte hue groups.";

            var painter = new Painter(File.ReadAllBytes(radarColFilePath), hues, tileDataFilePath, width, height);
            foreach (var block in MapCoordinateReader.EnumerateBlocks(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks))
                painter.Draw(block);

            painter.Shade();
            PngImageWriter.SaveRgbaAsPng(painter.Pixels, width, height, path);
            return string.Create(Invariant, $"Saved client world map {width}x{height} ({mapWidth}x{mapHeight} map + {Padding}px padding): {path}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to export the world map: {ex.Message}";
        }
    }

    /// <summary>The RGBA image and the altitude of the topmost thing drawn on each pixel.</summary>
    private sealed class Painter(byte[] radar, byte[] hues, string tileDataFilePath, int width, int height)
    {
        private const int Border = 1;
        private const int StaticArtOffset = 0x4000;
        private const int LandColorMask = 0x3FFF;
        private const int HueEntrySize = 88;
        private const int HueSampleOffset = 16 * 2; // the client takes color 16 of a hue
        private const ushort UnknownHueColor = 0x4000;
        private const float DarkerFactor = 80f / 100f;
        private const float LighterFactor = 100f / 80f;

        // The client's 5 bit to 8 bit channel table.
        private static readonly byte[] Channel =
        [
            0x00, 0x08, 0x10, 0x18, 0x20, 0x29, 0x31, 0x39, 0x41, 0x4A, 0x52, 0x5A, 0x62, 0x6A, 0x73, 0x7B,
            0x83, 0x8B, 0x94, 0x9C, 0xA4, 0xAC, 0xB4, 0xBD, 0xC5, 0xCD, 0xD5, 0xDE, 0xE6, 0xEE, 0xF6, 0xFF,
        ];

        private readonly sbyte[] _altitude = new sbyte[width * height];
        private readonly Dictionary<int, bool> _drawable = [];

        public byte[] Pixels { get; } = new byte[width * height * 4];

        public void Draw(MapBlockData block)
        {
            int left = block.BlockX * 8;
            int top = block.BlockY * 8;

            for (int tile = 0; tile < 64; tile++)
            {
                int pixel = PixelAt(left + tile % 8, top + tile / 8);
                SetColor(pixel, RadarColor(block.LandId(tile) & LandColorMask));
                _altitude[pixel] = block.LandZ(tile);
            }

            foreach (var item in block.Statics)
            {
                if (item.TileId is 0 or 0xFFFF || !CanBeDrawn(item.TileId))
                    continue;

                int pixel = PixelAt(left + item.X, top + item.Y);
                if (item.Z < _altitude[pixel])
                    continue;

                SetColor(pixel, item.Hue != 0 ? HueColor(item.Hue) : RadarColor(StaticArtOffset + item.TileId));
                _altitude[pixel] = (sbyte)item.Z;
            }
        }

        /// <summary>Darkens or lightens a pixel whose altitude differs from its lower left neighbor.</summary>
        public void Shade()
        {
            int mapWidth = width - 2 * Border;
            int mapHeight = height - 2 * Border;

            for (int y = 1; y < mapHeight - 1; y++)
            {
                for (int x = 1; x < mapWidth - 1; x++)
                {
                    int pixel = PixelAt(x, y);
                    int here = _altitude[pixel];
                    int neighbor = _altitude[PixelAt(x - 1, y + 1)];
                    var color = Pixels.AsSpan(pixel * 4, 3);
                    if (here == neighbor || (color[0] == 0 && color[1] == 0 && color[2] == 0))
                        continue;

                    float factor = here < neighbor ? DarkerFactor : LighterFactor;
                    for (int i = 0; i < color.Length; i++)
                        color[i] = (byte)Math.Min(255f, color[i] * factor);
                }
            }
        }

        private int PixelAt(int mapX, int mapY) => (mapY + Border) * width + mapX + Border;

        private void SetColor(int pixel, ushort color)
        {
            int offset = pixel * 4;
            Pixels[offset] = Channel[(color >> 10) & 0x1F];
            Pixels[offset + 1] = Channel[(color >> 5) & 0x1F];
            Pixels[offset + 2] = Channel[color & 0x1F];
            Pixels[offset + 3] = 255;
        }

        private ushort RadarColor(int index) =>
            index < radar.Length / 2 ? BitConverter.ToUInt16(radar, index * 2) : (ushort)0;

        private ushort HueColor(int hue)
        {
            if (hue >= hues.Length / HueGroupSize * 8)
                return UnknownHueColor;

            int index = hue - 1;
            int offset = index / 8 * HueGroupSize + 4 + index % 8 * HueEntrySize + HueSampleOffset;
            return BitConverter.ToUInt16(hues, offset);
        }

        private bool CanBeDrawn(int tileId)
        {
            if (!_drawable.TryGetValue(tileId, out var drawable))
                _drawable[tileId] = drawable = Classify(tileId);

            return drawable;
        }

        // The rules of the client's GameObject.CanBeDrawn.
        private bool Classify(int tileId)
        {
            if (tileId is 0x0001 or 0x21BC or 0x63D3 or (>= 0x2198 and <= 0x21A4) or (>= 0xA1FE and <= 0xA201))
                return false;

            TileFlag flags;
            try
            {
                flags = TileDataReader.GetItemDetail(tileDataFilePath, StaticArtOffset + tileId).Flags;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false; // tiledata has no entry for this static, so the client does not draw it
            }

            return tileId is 0x9E4C or 0x9E64 or 0x9E65 or 0x9E7D
                ? (flags & (TileFlag.Background | TileFlag.Surface)) == 0
                : (flags & TileFlag.NoDiagonal) == 0;
        }
    }
}
