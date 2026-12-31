using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Renders UO graphics to PNG files, because MCP tool results are text only. Each tool returns
/// the path it wrote. Only .png files are written; UO data files are read-only.
/// </summary>
[McpServerToolType]
internal static class VisualRenderTools
{
    private const int ItemTileStart = 0x4000;
    private const int MaxCellSize = 128;
    private const string OutputHelp =
        "Full path, or a file name without folders, ending in .png. Empty or a bare name goes to the uoaExport folder.";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Renders a land or item art tile from artLegacyMUL.uop to a PNG file. Land tiles (ID below 0x4000) default to uoaExport\\Land, item tiles to uoaExport\\Art.")]
    public static string RenderArtTile(
        [Description("Full path to artLegacyMUL.uop.")] string artUopFilePath,
        [Description("Tile ID (land 0 to 0x3FFF, items 0x4000 and up).")] int tileId,
        [Description(OutputHelp)] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(artUopFilePath);

        if (FirstMissing(artUopFilePath) is { } missing)
            return missing;

        if (tileId < 0)
            return "tileId must be 0 or greater.";

        return RenderTile(tileId, outputPngPath, () => ArtReader.GetArtTile(artUopFilePath, tileId));
    }

    [McpServerTool]
    [Description("Renders a land or item art tile from classic art.mul and artidx.mul to a PNG file. Tile ID is the idx index (land 0 to 0x3FFF, items 0x4000 and up).")]
    public static string RenderArtTileMul(
        [Description("Full path to artidx.mul.")] string artIdxFilePath,
        [Description("Full path to art.mul.")] string artMulFilePath,
        [Description("Tile ID to render.")] int tileId,
        [Description(OutputHelp)] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(artIdxFilePath);
        PathGuard.RequireFullyQualified(artMulFilePath);

        if (FirstMissing(artIdxFilePath, artMulFilePath) is { } missing)
            return missing;

        if (tileId < 0)
            return "tileId must be 0 or greater.";

        return RenderTile(tileId, outputPngPath, () => ArtReader.GetArtTileMul(artIdxFilePath, artMulFilePath, tileId));
    }

    [McpServerTool]
    [Description("Renders a gump from gumpartLegacyMUL.uop to a PNG file.")]
    public static string RenderGump(
        [Description("Full path to gumpartLegacyMUL.uop.")] string gumpArtUopFilePath,
        [Description("Gump ID to render.")] int gumpId,
        [Description(OutputHelp)] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(gumpArtUopFilePath);

        if (FirstMissing(gumpArtUopFilePath) is { } missing)
            return missing;

        if (gumpId < 0)
            return "gumpId must be 0 or greater.";

        return RenderGumpImage(gumpId, outputPngPath, () => GumpReader.GetGump(gumpArtUopFilePath, gumpId));
    }

    [McpServerTool]
    [Description("Renders a gump from classic gumpart.mul and gumpidx.mul to a PNG file.")]
    public static string RenderGumpMul(
        [Description("Full path to gumpidx.mul.")] string gumpIdxFilePath,
        [Description("Full path to gumpart.mul.")] string gumpMulFilePath,
        [Description("Gump ID to render.")] int gumpId,
        [Description(OutputHelp)] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(gumpIdxFilePath);
        PathGuard.RequireFullyQualified(gumpMulFilePath);

        if (FirstMissing(gumpIdxFilePath, gumpMulFilePath) is { } missing)
            return missing;

        if (gumpId < 0)
            return "gumpId must be 0 or greater.";

        return RenderGumpImage(gumpId, outputPngPath, () => GumpReader.GetGumpMul(gumpIdxFilePath, gumpMulFilePath, gumpId));
    }

    [McpServerTool]
    [Description("Renders a hue's 32 colors as a horizontal swatch strip PNG.")]
    public static string RenderHueSwatch(
        [Description("Full path to hues.mul.")] string huesFilePath,
        [Description("1-based hue ID (0 means 'no hue' and is not stored in the file).")] int hueId,
        [Description(OutputHelp)] string? outputPngPath = null,
        [Description("Width and height in pixels of each color cell, 1 to 128.")] int cellSize = 16)
    {
        PathGuard.RequireFullyQualified(huesFilePath);

        if (FirstMissing(huesFilePath) is { } missing)
            return missing;

        if (hueId < 1)
            return "hueId must be 1 or greater (0 means no hue).";

        if (cellSize is < 1 or > MaxCellSize)
            return "cellSize must be between 1 and 128.";

        var label = string.Create(Invariant, $"hue {hueId}");
        return Render(
            () => label,
            outputPngPath,
            string.Create(Invariant, $"hue{hueId}.png"),
            "Hue",
            "No hue found.",
            () =>
            {
                var hue = HuesReader.GetHue(huesFilePath, hueId);
                label = string.Create(Invariant, $"hue {hueId} (\"{hue.Name}\")");
                return Swatch(hue, cellSize);
            });
    }

    [McpServerTool]
    [Description("Renders the world overview map (Multimap.rle, black and white) to a PNG file.")]
    public static string RenderMultiMap(
        [Description("Full path to Multimap.rle.")] string multiMapRleFilePath,
        [Description(OutputHelp)] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(multiMapRleFilePath);

        if (FirstMissing(multiMapRleFilePath) is { } missing)
            return missing;

        return Render(
            () => "multi-map",
            outputPngPath,
            "multimap.png",
            "MultiMap",
            "Multimap.rle contained no renderable image data.",
            () => MultiMapReader.GetMultiMap(multiMapRleFilePath));
    }

    [McpServerTool]
    [Description("Renders a facet overview map (facet0N.mul, black and white) to a PNG file.")]
    public static string RenderFacetMap(
        [Description("Full path to the facetNN.mul file, e.g. facet00.mul.")] string facetMulFilePath,
        [Description(OutputHelp)] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(facetMulFilePath);

        if (FirstMissing(facetMulFilePath) is { } missing)
            return missing;

        return Render(
            () => "facet map",
            outputPngPath,
            $"facet_{Path.GetFileNameWithoutExtension(facetMulFilePath)}.png",
            "MultiMap",
            "Facet file contained no renderable image data.",
            () => FacetMapReader.GetFacetImage(facetMulFilePath));
    }

    [McpServerTool]
    [Description("Renders a ground texture from texmaps.mul and texidx.mul to a PNG file. These are the large repeating textures, not land art tiles.")]
    public static string RenderTexture(
        [Description("Full path to texidx.mul.")] string texIdxFilePath,
        [Description("Full path to texmaps.mul.")] string texMapsMulFilePath,
        [Description("Texture index to render.")] int textureId,
        [Description(OutputHelp)] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(texIdxFilePath);
        PathGuard.RequireFullyQualified(texMapsMulFilePath);

        if (FirstMissing(texIdxFilePath, texMapsMulFilePath) is { } missing)
            return missing;

        if (textureId < 0)
            return "textureId must be 0 or greater.";

        return Render(
            () => string.Create(Invariant, $"texture {textureId} (0x{textureId:X})"),
            outputPngPath,
            string.Create(Invariant, $"texture_0x{textureId:X}.png"),
            "Texture",
            string.Create(Invariant, $"No texture entry found for ID {textureId} (0x{textureId:X})."),
            () => TextureReader.GetTexture(texIdxFilePath, texMapsMulFilePath, textureId));
    }

    private static string RenderTile(int tileId, string? outputPngPath, Func<ArtImage?> decode)
    {
        bool isLand = tileId < ItemTileStart;

        // Land IDs are shown padded to 4 hex digits, item IDs at their natural width.
        var hex = tileId.ToString(isLand ? "X4" : "X", Invariant);
        return Render(
            () => string.Create(Invariant, $"{(isLand ? "LAND" : "ITEM")} tile {tileId} (0x{hex})"),
            outputPngPath,
            isLand ? $"land_0x{hex}.png" : $"art_0x{hex}.png",
            isLand ? "Land" : "Art",
            string.Create(Invariant, $"No art entry found for tile ID {tileId} (0x{hex})."),
            decode);
    }

    private static string RenderGumpImage(int gumpId, string? outputPngPath, Func<ArtImage?> decode) => Render(
        () => string.Create(Invariant, $"gump {gumpId} (0x{gumpId:X})"),
        outputPngPath,
        string.Create(Invariant, $"gump{gumpId}.png"),
        "Gump",
        string.Create(Invariant, $"No gump entry found for gump ID {gumpId} (0x{gumpId:X})."),
        decode);

    // A bad output path throws ArgumentException, which reaches the client as a tool error.
    private static string Render(
        Func<string> label,
        string? outputPngPath,
        string defaultFileName,
        string category,
        string noImage,
        Func<ArtImage?> decode)
    {
        try
        {
            var path = ExportPathResolver.Resolve(outputPngPath, defaultFileName, category);
            var image = decode();
            if (image is null)
                return noImage;

            PngImageWriter.SaveRgbaAsPng(image.Rgba, image.Width, image.Height, path);
            return string.Create(Invariant, $"Rendered {label()} ({image.Width}x{image.Height}) to: {path}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to render {label()}: {ex.Message}";
        }
    }

    private static ArtImage Swatch(HueEntry hue, int cellSize)
    {
        int width = hue.Colors.Count * cellSize;
        var rgba = new byte[width * cellSize * 4];

        for (int y = 0; y < cellSize; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var color = hue.Colors[x / cellSize];
                int offset = (y * width + x) * 4;
                (rgba[offset], rgba[offset + 1], rgba[offset + 2], rgba[offset + 3]) = (color.R, color.G, color.B, 255);
            }
        }

        return new ArtImage(width, cellSize, rgba);
    }

    private static string? FirstMissing(params string[] paths)
    {
        var missing = paths.FirstOrDefault(p => !File.Exists(p));
        return missing is null ? null : "File not found: " + missing;
    }
}
