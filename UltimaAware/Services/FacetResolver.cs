using System.Globalization;

namespace UltimaAware.Services;

/// <summary>The map, statics and index files of one facet, plus its size in 8x8 blocks.</summary>
internal sealed record FacetPaths(
    int Facet,
    string MapFile,
    string StaticsFile,
    string StaIdxFile,
    int WidthBlocks,
    int HeightBlocks);

/// <summary>
/// Turns a facet (map) number into the files inside the saved UO folder. Facets 0-5 have known
/// sizes; any higher number is a custom map, limited only by the files that exist.
/// </summary>
internal static class FacetResolver
{
    public const int MaxFacetBlocks = 1250;
    private const int MaxFacetTiles = MaxFacetBlocks * 8;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // Known sizes for facets 0-5, newest first.
    private static readonly (int Width, int Height)[][] DefaultSizes =
    [
        [(896, 512), (768, 512)], // 0 Felucca
        [(896, 512), (768, 512)], // 1 Trammel
        [(288, 200)],             // 2 Ilshenar
        [(320, 256)],             // 3 Malas
        [(181, 181)],             // 4 Tokuno
        [(160, 512)],             // 5 Ter Mur
    ];

    /// <summary>
    /// Converts a size in tiles to 8x8 blocks. 0 means not given and leaves blocks unchanged.
    /// Sizes that are not divisible by 8 crash the client, so they are rejected.
    /// </summary>
    public static bool TryTilesToBlocks(int tiles, ref int blocks, out string error)
    {
        error = string.Empty;
        if (tiles == 0)
            return true;

        if (tiles < 0 || tiles % 8 != 0)
        {
            error = string.Create(Invariant, $"{tiles} tiles is not divisible by 8. Map sizes must be divisible by 8 (the nearest are {tiles / 8 * 8} and {(tiles / 8 + 1) * 8}).");
            return false;
        }

        if (tiles > MaxFacetTiles)
        {
            error = string.Create(Invariant, $"{tiles} tiles is larger than the maximum of {MaxFacetTiles} tiles.");
            return false;
        }

        int converted = tiles / 8;
        if (blocks > 0 && blocks != converted)
        {
            error = string.Create(Invariant, $"facetWidthBlocks ({blocks}) and facetWidthTiles ({tiles} = {converted} blocks) disagree. Give only one.");
            return false;
        }

        blocks = converted;
        return true;
    }

    /// <param name="facet">Facet number, 0 or higher.</param>
    /// <param name="uoDirectory">UO folder; the saved one is used when empty.</param>
    /// <param name="widthBlocks">Width in blocks for custom sizes, or 0.</param>
    /// <param name="heightBlocks">Height in blocks, or 0.</param>
    /// <param name="paths">The files and size when the method returns true.</param>
    /// <param name="error">Why the facet could not be resolved.</param>
    public static bool TryResolve(int facet, string? uoDirectory, int widthBlocks, int heightBlocks, out FacetPaths paths, out string error)
    {
        paths = null!;
        error = string.Empty;

        if (facet < 0)
        {
            error = "Facet must be 0 or higher.";
            return false;
        }

        var directory = string.IsNullOrWhiteSpace(uoDirectory) ? DirectoryService.LoadSavedDirectory() : uoDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            error = "No UO folder is saved. Call set_uo_directory first, or pass the file paths directly.";
            return false;
        }

        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
        {
            error = $"UO folder not found: {directory}";
            return false;
        }

        var uop = Path.Combine(directory, string.Create(Invariant, $"map{facet}LegacyMUL.uop"));
        var map = File.Exists(uop) ? uop : Path.Combine(directory, string.Create(Invariant, $"map{facet}.mul"));
        var statics = Path.Combine(directory, string.Create(Invariant, $"statics{facet}.mul"));
        var staIdx = Path.Combine(directory, string.Create(Invariant, $"staidx{facet}.mul"));

        foreach (var file in new[] { map, statics, staIdx })
        {
            if (!File.Exists(file))
            {
                error = $"File not found: {file}";
                return false;
            }
        }

        long blocks;
        try
        {
            blocks = MapCoordinateReader.CountBlocks(map);
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            error = ex.Message;
            return false;
        }

        if (!TrySize(Path.GetFileName(map), facet, blocks, widthBlocks, heightBlocks, out int width, out int height, out error))
            return false;

        if (width < 1 || width > MaxFacetBlocks)
        {
            error = string.Create(Invariant, $"The facet width would be {width} blocks; it must be between 1 and {MaxFacetBlocks}.");
            return false;
        }

        paths = new FacetPaths(facet, map, statics, staIdx, width, height);
        return true;
    }

    private static bool TrySize(string mapName, int facet, long blocks, int widthBlocks, int heightBlocks, out int width, out int height, out string error)
    {
        width = widthBlocks;
        height = heightBlocks;
        error = string.Empty;

        if (widthBlocks > 0 && heightBlocks > 0)
        {
            long given = (long)widthBlocks * heightBlocks;
            if (given == blocks)
                return true;

            error = string.Create(Invariant, $"{mapName} holds {blocks} blocks, but {widthBlocks} x {heightBlocks} blocks ({widthBlocks * 8L} x {heightBlocks * 8L} tiles) = {given} blocks. The size you gave does not match the file.");
            return false;
        }

        if (heightBlocks > 0)
        {
            if (blocks % heightBlocks != 0)
            {
                error = string.Create(Invariant, $"{mapName} holds {blocks} blocks, which does not divide evenly by height {heightBlocks} blocks ({heightBlocks * 8L} tiles). The height is wrong.");
                return false;
            }

            width = (int)Math.Min(blocks / heightBlocks, int.MaxValue);
            return true;
        }

        if (widthBlocks > 0)
        {
            if (blocks % widthBlocks != 0)
            {
                error = string.Create(Invariant, $"{mapName} holds {blocks} blocks, which does not divide evenly by width {widthBlocks} blocks ({widthBlocks * 8L} tiles). The width is wrong.");
                return false;
            }

            height = (int)(blocks / widthBlocks);
            return true;
        }

        if (facet < DefaultSizes.Length)
        {
            foreach (var (knownWidth, knownHeight) in DefaultSizes[facet])
            {
                if ((long)knownWidth * knownHeight == blocks)
                {
                    width = knownWidth;
                    height = knownHeight;
                    return true;
                }
            }
        }

        var fits = new List<(int Width, int Height)>();
        for (int candidate = 1; candidate <= MaxFacetBlocks; candidate++)
        {
            if (blocks % candidate == 0 && blocks / candidate <= MaxFacetBlocks)
                fits.Add((candidate, (int)(blocks / candidate)));
        }

        if (fits.Count == 1)
        {
            (width, height) = fits[0];
            return true;
        }

        if (fits.Count == 0)
        {
            error = string.Create(Invariant, $"{mapName} holds {blocks} blocks, which cannot form any map of at most {MaxFacetBlocks} x {MaxFacetBlocks} blocks ({MaxFacetTiles} x {MaxFacetTiles} tiles). The file is not a valid map size.");
            return false;
        }

        var examples = string.Join("; ", fits.Take(12).Select(f => string.Create(Invariant, $"{f.Width} x {f.Height} blocks = {f.Width * 8} x {f.Height * 8} tiles")));
        error = string.Create(Invariant, $"{mapName} holds {blocks} blocks and {fits.Count} valid sizes fit it (e.g. {examples}). QUESTION: is this a legacy map (Map0-5) or a custom map? If custom, call again with facetWidthTiles and facetHeightTiles (e.g. Trammel size = 7168 x 4096).");
        return false;
    }
}
