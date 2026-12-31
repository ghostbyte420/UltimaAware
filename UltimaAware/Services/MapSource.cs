using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace UltimaAware.Services;

/// <summary>
/// The map files a tool call works on, taken from a facet number or from explicit full paths.
/// Also holds the limits shared by the map tools.
/// </summary>
internal sealed record MapSource(string MapFile, string StaticsFile, string StaIdxFile, int WidthBlocks)
{
    public const int MaxArea = 512 * 512;
    public const int MaxListedResults = 500;
    public const string AreaError = "Region must be positive and at most 512x512 tiles.";
    public const string MaxResultsError = "maxResults must be between 1 and 500.";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static bool IsBadArea(int width, int height) => width <= 0 || height <= 0 || (long)width * height > MaxArea;

    public static bool IsBadMaxResults(int maxResults) => maxResults < 1 || maxResults > MaxListedResults;

    /// <summary>Errors from damaged or unreadable data files, reported to the caller as text.</summary>
    public static bool IsReadError(Exception ex) =>
        ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException;

    /// <summary>Returns false with a message; throws ArgumentException for a path that is not fully qualified.</summary>
    public static bool TryResolve(
        int? facet,
        string? mapFilePath,
        string? staticsFilePath,
        string? staIdxFilePath,
        int widthBlocks,
        int widthTiles,
        int heightTiles,
        bool needStatics,
        [NotNullWhen(true)] out MapSource? source,
        out string error)
    {
        source = null;
        RequireIfGiven(mapFilePath);
        RequireIfGiven(staticsFilePath);
        RequireIfGiven(staIdxFilePath);

        if (widthBlocks < 0 || widthBlocks > FacetResolver.MaxFacetBlocks)
        {
            error = string.Create(Invariant, $"facetWidthBlocks must be between 1 and {FacetResolver.MaxFacetBlocks}.");
            return false;
        }

        if (!FacetResolver.TryTilesToBlocks(widthTiles, ref widthBlocks, out error))
            return false;

        int heightBlocks = 0;
        if (!FacetResolver.TryTilesToBlocks(heightTiles, ref heightBlocks, out error))
            return false;

        if (facet.HasValue)
        {
            if (!FacetResolver.TryResolve(facet.Value, null, widthBlocks, heightBlocks, out var paths, out error))
                return false;

            source = new MapSource(paths.MapFile, paths.StaticsFile, paths.StaIdxFile, paths.WidthBlocks);
            return true;
        }

        if (widthBlocks <= 0)
        {
            error = "Give a facet number, or the width (facetWidthTiles or facetWidthBlocks) with the file paths. The width is never guessed.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(mapFilePath)
            || (needStatics && (string.IsNullOrWhiteSpace(staticsFilePath) || string.IsNullOrWhiteSpace(staIdxFilePath))))
        {
            error = "Give a facet number, or all needed file paths.";
            return false;
        }

        var required = needStatics ? new[] { mapFilePath, staticsFilePath!, staIdxFilePath! } : [mapFilePath];
        foreach (var file in required)
        {
            if (!File.Exists(file))
            {
                error = $"File not found: {file}";
                return false;
            }
        }

        if (heightBlocks > 0)
        {
            try
            {
                long blocks = MapCoordinateReader.CountBlocks(mapFilePath);
                long given = (long)widthBlocks * heightBlocks;
                if (given != blocks)
                {
                    error = string.Create(Invariant, $"{Path.GetFileName(mapFilePath)} holds {blocks} blocks, but {widthBlocks} x {heightBlocks} blocks = {given} blocks. The size you gave does not match the file.");
                    return false;
                }
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                error = ex.Message;
                return false;
            }
        }

        source = new MapSource(mapFilePath, staticsFilePath ?? string.Empty, staIdxFilePath ?? string.Empty, widthBlocks);
        return true;
    }

    private static void RequireIfGiven(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
            PathGuard.RequireFullyQualified(path);
    }
}
