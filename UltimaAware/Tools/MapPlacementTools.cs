using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Coordinate list validator and house footprint check. Read-only.</summary>
[McpServerToolType]
internal static partial class MapPlacementTools
{
    private const int MaxCoordinates = 500;
    private const int MaxCoordinateText = 20000;
    private const int MaxFootprint = 64;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"(-?\d+)\s*[, ]\s*(-?\d+)", RegexOptions.None, 2000)]
    private static partial Regex NumberPair();

    [McpServerTool]
    [Description("Validates a list of coordinates (one 'x,y' or 'x y' per line, or separated by ';', max 500) against a map: out of bounds, water, impassable land, or blocked by a static. Read-only.")]
    public static string ValidateCoordinateList(
        [Description("Coordinates, e.g. '1432,1696' on each line or separated by ';' (max 20000 characters).")] string coordinates,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to the map file. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);

        if (string.IsNullOrWhiteSpace(coordinates))
            return "No coordinates given.";

        if (coordinates.Length > MaxCoordinateText)
            return string.Create(Invariant, $"The coordinate text is longer than {MaxCoordinateText} characters.");

        var points = new List<(int X, int Y)>();
        try
        {
            foreach (Match match in NumberPair().Matches(coordinates))
            {
                if (!int.TryParse(match.Groups[1].Value, NumberStyles.AllowLeadingSign, Invariant, out int px)
                    || !int.TryParse(match.Groups[2].Value, NumberStyles.AllowLeadingSign, Invariant, out int py))
                {
                    return $"Coordinate '{match.Value}' has a number that is too large.";
                }

                if (points.Count == MaxCoordinates)
                    return string.Create(Invariant, $"Too many coordinates; the maximum is {MaxCoordinates}.");

                points.Add((px, py));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return "The coordinate text took too long to read. Put one 'x,y' on each line.";
        }

        if (points.Count == 0)
            return "No 'x,y' pairs found in the text.";

        if (!File.Exists(tileDataFilePath))
            return "tiledata.mul not found: " + tileDataFilePath;

        if (!MapSource.TryResolve(facet, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, true, out var source, out var error))
            return error;

        try
        {
            int widthTiles = source.WidthBlocks * 8;
            int heightTiles = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, source.WidthBlocks) * 8;
            var checker = new TileBlockChecker(tileDataFilePath);
            int ok = 0;
            var lines = new List<string>();
            foreach (var (px, py) in points)
            {
                string? problem = "outside the map";
                if (px >= 0 && py >= 0 && px < widthTiles && py < heightTiles)
                {
                    var tile = MapCoordinateReader.GetCoordinate(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, px, py);
                    problem = Describe(checker.Check(tile));
                }

                if (problem is null)
                    ok++;
                else
                    lines.Add(string.Create(Invariant, $"({px},{py}): {problem}"));
            }

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"{points.Count} coordinates checked on a {widthTiles}x{heightTiles} map: {ok} ok, {points.Count - ok} with problems.");
            foreach (var line in lines)
                sb.AppendLine(Invariant, $"  {line}");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to validate coordinates: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Checks whether a house footprint (rectangle, max 64x64 tiles) can be placed: every tile must be on the map, not water, not impassable land, not blocked by a static, and the land Z spread must be within maxZSpread. Heuristic, not the server's exact house rules. Read-only.")]
    public static string CheckHousePlacement(
        [Description("Footprint top-left X.")] int x,
        [Description("Footprint top-left Y.")] int y,
        [Description("Footprint width in tiles.")] int width,
        [Description("Footprint height in tiles.")] int height,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to the map file. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0,
        [Description("Largest allowed difference between the highest and lowest land Z (default 5).")] int maxZSpread = 5,
        [Description("Max problem tiles to list, 1 to 500 (default 20).")] int maxResults = 20)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);

        if (width <= 0 || height <= 0 || width > MaxFootprint || height > MaxFootprint)
            return string.Create(Invariant, $"Footprint must be positive and at most {MaxFootprint}x{MaxFootprint} tiles.");

        if (MapSource.IsBadMaxResults(maxResults))
            return MapSource.MaxResultsError;

        if (!File.Exists(tileDataFilePath))
            return "tiledata.mul not found: " + tileDataFilePath;

        if (!MapSource.TryResolve(facet, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, true, out var source, out var error))
            return error;

        try
        {
            int widthTiles = source.WidthBlocks * 8;
            int heightTiles = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, source.WidthBlocks) * 8;
            if (x < 0 || y < 0 || (long)x + width > widthTiles || (long)y + height > heightTiles)
                return string.Create(Invariant, $"Footprint ({x},{y}) {width}x{height} is outside the {widthTiles}x{heightTiles} map.");

            var checker = new TileBlockChecker(tileDataFilePath);
            int minZ = int.MaxValue, maxZ = int.MinValue, bad = 0;
            var lines = new List<string>();
            foreach (var t in MapCoordinateReader.EnumerateRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, width, height))
            {
                minZ = Math.Min(minZ, t.LandZ);
                maxZ = Math.Max(maxZ, t.LandZ);
                string? problem = Describe(checker.Check(t));
                if (problem is null)
                    continue;

                bad++;
                if (lines.Count < maxResults)
                    lines.Add(string.Create(Invariant, $"({t.X},{t.Y}): {problem}"));
            }

            int spread = maxZ - minZ;
            string verdict = bad == 0 && spread <= maxZSpread ? "CAN be placed" : "CANNOT be placed";
            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Footprint ({x},{y}) {width}x{height}: {verdict}. {bad} blocked tiles, land Z {minZ}..{maxZ} (spread {spread}, allowed {maxZSpread}).");
            foreach (var line in lines)
                sb.AppendLine(Invariant, $"  {line}");

            if (bad > lines.Count)
                sb.AppendLine(Invariant, $"  ... {bad - lines.Count} more not listed");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to check house placement: {ex.Message}";
        }
    }

    private static string? Describe((TileBlock Block, string Reason) result) => result.Block switch
    {
        TileBlock.None => null,
        TileBlock.Static => "blocked by " + result.Reason,
        _ => result.Reason,
    };
}
