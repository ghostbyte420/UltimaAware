using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Text "eyes" for an AI agent: edge-seam scoring of land tiles against their four neighbours.
/// Land art is a 44x44 diamond; neighbours are NE=(x,y-1), SE=(x+1,y), SW=(x,y+1), NW=(x-1,y).
/// </summary>
[McpServerToolType]
internal static class TransitionFitTools
{
    private const int LandSize = 44;
    private const int FirstItemId = 0x4000;
    private const int MaxCandidates = 4000;
    private const int MaxTop = 1000;
    private const int MaxFacetWidthBlocks = 1250;
    private const string Ramp = " .:-=+*#%@";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly string[] EdgeNames = ["NE", "SE", "SW", "NW"];

    [McpServerTool]
    [Description("Scores how well a candidate LAND tile ID fits at a map coordinate by comparing its four diamond edges to the neighbouring land tiles' facing edges (mean RGB distance, lower = better seam). Verdict is heuristic: <25 good, <50 fair, else poor.")]
    public static string TestTransitionFit(
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop.")] string mapFilePath,
        [Description("Full path to staticsN.mul.")] string staticsMulFilePath,
        [Description("Full path to staidxN.mul.")] string staIdxMulFilePath,
        [Description("Full path to artidx.mul.")] string artIdxFilePath,
        [Description("Full path to art.mul.")] string artMulFilePath,
        [Description("Facet width in 8x8 blocks, 1-1250.")] int facetWidthBlocks,
        [Description("Tile X.")] int x,
        [Description("Tile Y.")] int y,
        [Description("Candidate land tile ID (0-0x3FFF) to test at this coordinate.")] int candidateTileId)
    {
        var problem = Validate(facetWidthBlocks, mapFilePath, staticsMulFilePath, staIdxMulFilePath, artIdxFilePath, artMulFilePath);
        if (problem is not null)
            return problem;
        try
        {
            var cache = new Dictionary<int, ArtImage?>();
            var neighbours = ReadNeighbours(mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, x, y);
            var (score, detail) = Score(candidateTileId, neighbours, artIdxFilePath, artMulFilePath, cache);
            return string.Create(Invariant, $"Candidate 0x{candidateTileId:X4} at ({x},{y}): score={score:F1} -> {Verdict(score)}\n{detail}");
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return "Failed: " + ex.Message;
        }
    }

    [McpServerTool]
    [Description("Ranks many candidate land tile IDs for a map coordinate by edge-seam fit against its four neighbours (best first). candidates is a comma list of IDs and ranges, decimal or 0x hex, e.g. '0x1A-0x30,100,0x2AB'. Includes the tile currently on the map for comparison.")]
    public static string RankTransitionCandidates(
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop.")] string mapFilePath,
        [Description("Full path to staticsN.mul.")] string staticsMulFilePath,
        [Description("Full path to staidxN.mul.")] string staIdxMulFilePath,
        [Description("Full path to artidx.mul.")] string artIdxFilePath,
        [Description("Full path to art.mul.")] string artMulFilePath,
        [Description("Facet width in 8x8 blocks, 1-1250.")] int facetWidthBlocks,
        [Description("Tile X.")] int x,
        [Description("Tile Y.")] int y,
        [Description("Candidate IDs/ranges, e.g. '0x1A-0x30,100'.")] string candidates,
        [Description("How many top results to return, 1-1000. Default 10.")] int top = 10)
    {
        var problem = Validate(facetWidthBlocks, mapFilePath, staticsMulFilePath, staIdxMulFilePath, artIdxFilePath, artMulFilePath);
        if (problem is not null)
            return problem;
        if (top is < 1 or > MaxTop)
            return "top must be from 1 to 1000.";
        try
        {
            var ids = ParseIds(candidates ?? "");
            if (ids.Count == 0)
                return "No valid candidate IDs.";
            if (ids.Count > MaxCandidates)
                return "Too many candidates (max 4000).";

            var cache = new Dictionary<int, ArtImage?>();
            var neighbours = ReadNeighbours(mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, x, y);
            int current = MapCoordinateReader.GetCoordinate(mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, x, y, false).LandTileId;
            if (!ids.Contains(current))
                ids.Add(current);

            var ranked = ids
                .Select(id => (Id: id, Score: Score(id, neighbours, artIdxFilePath, artMulFilePath, cache).Score))
                .OrderBy(r => r.Score)
                .ToList();

            var sb = new StringBuilder();
            var around = string.Join(" ", neighbours.Select(n => n.ToString("X4", Invariant)).Select(h => "0x" + h));
            sb.AppendLine(Invariant, $"({x},{y}) neighbours NE/SE/SW/NW = {around}; current=0x{current:X4}");
            foreach (var r in ranked.Take(top))
                sb.AppendLine(Invariant, $"0x{r.Id:X4}  score={r.Score:F1}  {Verdict(r.Score)}{(r.Id == current ? "  <- current" : "")}");
            int rank = ranked.FindIndex(r => r.Id == current) + 1;
            sb.AppendLine(Invariant, $"Current tile ranks {rank} of {ranked.Count}.");
            return sb.ToString();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return "Failed: " + ex.Message;
        }
    }

    [McpServerTool]
    [Description("Returns a text preview of one art tile from art.mul/artidx.mul: a luminance ASCII picture (downsampled 2x vertically), average color, and for land tiles the average color of each diamond edge (NE/SE/SW/NW).")]
    public static string DescribeArtTileMul(
        [Description("Full path to artidx.mul.")] string artIdxFilePath,
        [Description("Full path to art.mul.")] string artMulFilePath,
        [Description("Tile ID (land 0-0x3FFF, items 0x4000+).")] int tileId)
    {
        PathGuard.RequireFullyQualified(artIdxFilePath);
        PathGuard.RequireFullyQualified(artMulFilePath);
        if (!File.Exists(artIdxFilePath))
            return "File not found: " + artIdxFilePath;
        if (!File.Exists(artMulFilePath))
            return "File not found: " + artMulFilePath;
        try
        {
            var image = ArtReader.GetArtTileMul(artIdxFilePath, artMulFilePath, tileId);
            if (image is null)
                return string.Create(Invariant, $"No art for tile {tileId}.");

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Tile 0x{tileId:X4} {image.Width}x{image.Height}");
            AppendAscii(sb, image);
            sb.AppendLine("Average color: " + ColorText(Average(image)));
            if (tileId < FirstItemId && image.Width == LandSize && image.Height == LandSize)
            {
                for (int edge = 0; edge < 4; edge++)
                    sb.AppendLine(Invariant, $"Edge {EdgeNames[edge]}: {ColorText(EdgeAverage(image, edge))}");
            }
            return sb.ToString();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return "Failed: " + ex.Message;
        }
    }

    private static bool IsExpected(Exception ex) => MapSource.IsReadError(ex) || ex is ArgumentException;

    private static string? Validate(int facetWidthBlocks, params string[] files)
    {
        foreach (var f in files)
        {
            PathGuard.RequireFullyQualified(f);
            if (!File.Exists(f))
                return "File not found: " + f;
        }
        return facetWidthBlocks is < 1 or > MaxFacetWidthBlocks ? "facetWidthBlocks must be from 1 to 1250." : null;
    }

    private static int[] ReadNeighbours(string map, string statics, string staidx, int width, int x, int y)
    {
        int Id(int nx, int ny) => nx < 0 || ny < 0 ? 0
            : MapCoordinateReader.GetCoordinate(map, statics, staidx, width, nx, ny, false).LandTileId;
        return [Id(x, y - 1), Id(x + 1, y), Id(x, y + 1), Id(x - 1, y)];
    }

    private static (double Score, string Detail) Score(int candidate, int[] neighbours, string idx, string mul,
        Dictionary<int, ArtImage?> cache)
    {
        ArtImage? Get(int id)
        {
            if (!cache.TryGetValue(id, out var image))
                cache[id] = image = ArtReader.GetArtTileMul(idx, mul, id);
            return image;
        }

        var me = Get(candidate);
        if (me is null || me.Width != LandSize || me.Height != LandSize)
            return (999, "Candidate has no 44x44 land art.\n");

        var sb = new StringBuilder();
        double total = 0;
        int used = 0;
        for (int e = 0; e < 4; e++)
        {
            var other = Get(neighbours[e]);
            if (other is null || other.Width != LandSize || other.Height != LandSize)
            {
                sb.AppendLine(Invariant, $"  {EdgeNames[e]} vs 0x{neighbours[e]:X4}: neighbour has no land art");
                continue;
            }
            double distance = EdgeDistance(me, other, e);
            sb.AppendLine(Invariant, $"  {EdgeNames[e]} vs 0x{neighbours[e]:X4}: dist={distance:F1}");
            total += distance;
            used++;
        }
        return (used == 0 ? 999 : total / used, sb.ToString());
    }

    /// <summary>Pixel k (0-21) along one diamond edge: 0=NE, 1=SE, 2=SW, 3=NW.</summary>
    private static (int Row, int Column) EdgePixel(int edge, int k) => edge switch
    {
        0 => (k, 22 + k),
        1 => (22 + k, 43 - k),
        2 => (22 + k, k),
        _ => (k, 21 - k),
    };

    /// <summary>Mean RGB distance along one edge between a tile and the neighbour's facing edge.</summary>
    private static double EdgeDistance(ArtImage me, ArtImage other, int edge)
    {
        double sum = 0;
        int n = 0;
        for (int k = 0; k < 22; k++)
        {
            var (row, column) = EdgePixel(edge, k);
            var (otherRow, otherColumn) = edge switch
            {
                0 => (k + 22, k),
                1 => (k, 21 - k),
                2 => (k, 22 + k),
                _ => (22 + k, 43 - k),
            };
            int a = (row * LandSize + column) * 4, b = (otherRow * LandSize + otherColumn) * 4;
            if (me.Rgba[a + 3] == 0 || other.Rgba[b + 3] == 0)
                continue;
            double dr = me.Rgba[a] - other.Rgba[b];
            double dg = me.Rgba[a + 1] - other.Rgba[b + 1];
            double db = me.Rgba[a + 2] - other.Rgba[b + 2];
            sum += Math.Sqrt(dr * dr + dg * dg + db * db) / 1.732; // scales the distance to 0-255
            n++;
        }
        return n == 0 ? 255 : sum / n;
    }

    private static void AppendAscii(StringBuilder sb, ArtImage image)
    {
        for (int y = 0; y < image.Height; y += 2)
        {
            for (int x = 0; x < image.Width; x++)
            {
                int i = (y * image.Width + x) * 4;
                if (image.Rgba[i + 3] == 0)
                {
                    sb.Append(' ');
                    continue;
                }
                double luminance = (0.299 * image.Rgba[i] + 0.587 * image.Rgba[i + 1] + 0.114 * image.Rgba[i + 2]) / 255.0;
                sb.Append(Ramp[Math.Clamp((int)(luminance * (Ramp.Length - 1) + 0.5), 1, Ramp.Length - 1)]);
            }
            sb.AppendLine();
        }
    }

    private static (int R, int G, int B) EdgeAverage(ArtImage image, int edge) =>
        Mean(image, Enumerable.Range(0, 22).Select(k =>
        {
            var (row, column) = EdgePixel(edge, k);
            return (row * LandSize + column) * 4;
        }));

    private static (int R, int G, int B) Average(ArtImage image) =>
        Mean(image, Enumerable.Range(0, image.Width * image.Height).Select(p => p * 4));

    private static (int R, int G, int B) Mean(ArtImage image, IEnumerable<int> offsets)
    {
        long r = 0, g = 0, b = 0;
        int n = 0;
        foreach (var i in offsets)
        {
            if (image.Rgba[i + 3] == 0)
                continue;
            r += image.Rgba[i];
            g += image.Rgba[i + 1];
            b += image.Rgba[i + 2];
            n++;
        }
        return n == 0 ? (0, 0, 0) : ((int)(r / n), (int)(g / n), (int)(b / n));
    }

    private static string ColorText((int R, int G, int B) c) => string.Create(Invariant, $"#{c.R:X2}{c.G:X2}{c.B:X2}");

    private static string Verdict(double score) => score < 25 ? "GOOD" : score < 50 ? "FAIR" : "POOR";

    private static List<int> ParseIds(string text)
    {
        var result = new List<int>();
        var seen = new HashSet<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var range = part.Split('-', 2, StringSplitOptions.TrimEntries);
            if (!TryNumber(range[0], out int a))
                continue;
            int b = a;
            if (range.Length == 2 && !TryNumber(range[1], out b))
                continue;
            int last = Math.Min(Math.Max(a, b), FirstItemId - 1);
            for (int i = Math.Max(Math.Min(a, b), 0); i <= last && result.Count <= MaxCandidates; i++)
            {
                if (seen.Add(i))
                    result.Add(i);
            }
        }
        return result;
    }

    private static bool TryNumber(string s, out int value) =>
        s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(s.AsSpan(2), NumberStyles.AllowHexSpecifier, Invariant, out value)
            : int.TryParse(s, NumberStyles.Integer, Invariant, out value);
}
