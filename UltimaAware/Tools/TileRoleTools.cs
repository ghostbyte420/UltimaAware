using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Reads the user-owned TileRoles.txt so tools never guess what an art ID is for.
/// Read-only: never writes to map, statics, tiledata or art files.
/// </summary>
[McpServerToolType]
internal static class TileRoleTools
{
    private const int StaticArtOffset = 0x4000;
    private const int MaxLandTileId = 0x3FFF;
    private const int MaxStaticTileId = 0xFFFF;
    private const int MaxFacetBlocks = 1250;
    private const int MaxRegionArea = 512 * 512;
    private const long MaxRoleFileBytes = 1024 * 1024;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private sealed record RoleRule(bool IsStatic, int From, int To, string Role, string Note);

    [McpServerTool]
    [Description("Lists the tile roles defined in the user-owned TileRoles.txt (what each land/static ID range is for). Read-only.")]
    public static string ListTileRoles(
        [Description("Optional full path to TileRoles.txt (default: next to the server executable).")] string? roleFilePath = null)
    {
        string path = ResolveRoleFile(roleFilePath);
        try
        {
            var (rules, error) = Load(path);
            if (error is not null)
                return error;

            var sb = new StringBuilder();
            sb.Append(Invariant, $"{rules.Count} role rule(s) from {path}:\n");
            foreach (var r in rules)
                sb.AppendLine(Invariant, $"  {(r.IsStatic ? "static" : "land  ")} {r.From}-{r.To}  {r.Role}  {r.Note}");

            return sb.ToString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Failed to read {path}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Counts every land and static ID in a map region by its role from TileRoles.txt, and lists IDs that are NOT in the role file (marking Wet ones) so nothing is guessed. Never judges Z differences. Read-only.")]
    public static string SurveyTileRoles(
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop.")] string mapFilePath,
        [Description("Full path to staticsN.mul.")] string staticsMulFilePath,
        [Description("Full path to staidxN.mul.")] string staIdxMulFilePath,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Facet width in 8x8 blocks, 1 to 1250 (181 for map4).")] int facetWidthBlocks,
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles (max area 512x512).")] int width,
        [Description("Region height in tiles (max area 512x512).")] int height,
        [Description("Optional full path to TileRoles.txt.")] string? roleFilePath = null)
    {
        PathGuard.RequireFullyQualified(mapFilePath);
        PathGuard.RequireFullyQualified(staticsMulFilePath);
        PathGuard.RequireFullyQualified(staIdxMulFilePath);
        PathGuard.RequireFullyQualified(tileDataFilePath);
        string rolePath = ResolveRoleFile(roleFilePath);

        if (facetWidthBlocks < 1 || facetWidthBlocks > MaxFacetBlocks)
            throw new ArgumentOutOfRangeException(nameof(facetWidthBlocks), $"facetWidthBlocks must be between 1 and {MaxFacetBlocks}.");

        if (!File.Exists(mapFilePath) || !File.Exists(tileDataFilePath))
            return "Map file or tiledata.mul not found.";

        if (width < 1 || height < 1 || (long)width * height > MaxRegionArea)
            return "Region too large or empty: max area is 262144 tiles.";

        try
        {
            var (rules, error) = Load(rolePath);
            if (error is not null)
                return error;

            var cells = MapCoordinateReader.GetRegion(
                mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, x, y, width, height);

            var roleCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var unlistedLand = new SortedDictionary<int, int>();
            var unlistedStatic = new SortedDictionary<int, int>();
            foreach (var cell in cells)
            {
                Count(rules, isStatic: false, cell.LandTileId, roleCounts, unlistedLand);
                foreach (var item in cell.Statics)
                    Count(rules, isStatic: true, item.TileId, roleCounts, unlistedStatic);
            }

            var sb = new StringBuilder();
            sb.Append(Invariant, $"Region ({x},{y}) {width}x{height}, roles from {rolePath}\nRole counts:\n");
            foreach (var (role, count) in roleCounts)
                sb.AppendLine(Invariant, $"  {role} x{count}");

            sb.AppendLine("Land IDs not in the role file (top 25 by count; * = Wet in tiledata):");
            foreach (var (id, count) in unlistedLand.OrderByDescending(k => k.Value).Take(25))
            {
                var detail = TileDataReader.GetLandDetail(tileDataFilePath, id & MaxLandTileId);
                sb.AppendLine(Invariant, $"  {id} '{detail.Name}' x{count}{(detail.Flags.HasFlag(TileFlag.Wet) ? " *" : "")}");
            }

            sb.AppendLine("Static IDs not in the role file (top 25 by count; * = Wet in tiledata):");
            foreach (var (id, count) in unlistedStatic.OrderByDescending(k => k.Value).Take(25))
            {
                var (name, wet) = DescribeStatic(tileDataFilePath, id);
                sb.AppendLine(Invariant, $"  {id} '{name}' x{count}{(wet ? " *" : "")}");
            }

            return sb.ToString();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            return $"Failed to survey the region: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Describes the pixel shape of one art tile from art.mul/artidx.mul: bounding box, how much of its box is filled, left/right/top/bottom fill, and the role from TileRoles.txt. A hint to help tell caps from full tiles; the role file stays the authority. Read-only.")]
    public static string DescribeTileShape(
        [Description("Full path to artidx.mul.")] string artIdxFilePath,
        [Description("Full path to art.mul.")] string artMulFilePath,
        [Description("Tile ID as stored in the map (land 0-16383, or static ID 0-65535).")] int tileId,
        [Description("True if tileId is a static/item ID (the 0x4000 offset is added for you).")] bool isStatic,
        [Description("Optional full path to TileRoles.txt.")] string? roleFilePath = null)
    {
        PathGuard.RequireFullyQualified(artIdxFilePath);
        PathGuard.RequireFullyQualified(artMulFilePath);
        string rolePath = ResolveRoleFile(roleFilePath);

        int maxTileId = isStatic ? MaxStaticTileId : MaxLandTileId;
        if (tileId < 0 || tileId > maxTileId)
            throw new ArgumentOutOfRangeException(nameof(tileId), $"tileId must be between 0 and {maxTileId}.");

        try
        {
            var (rules, error) = Load(rolePath);
            if (error is not null)
                return error;

            var image = ArtReader.GetArtTileMul(artIdxFilePath, artMulFilePath, isStatic ? StaticArtOffset + tileId : tileId);
            string role = RoleOf(rules, isStatic, tileId) ?? "(not in role file)";
            string label = string.Create(Invariant, $"{(isStatic ? "static" : "land")} {tileId}");

            return image is null ? $"{label}: no art. Role: {role}" : DescribeShape(image, label, role);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return $"Failed to describe tile {tileId.ToString(Invariant)}: {ex.Message}";
        }
    }

    private static string DescribeShape(ArtImage image, string label, string role)
    {
        int minX = image.Width, minY = image.Height, maxX = -1, maxY = -1, filled = 0;
        long red = 0, green = 0, blue = 0;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                int i = (y * image.Width + x) * 4;
                if (image.Rgba[i + 3] == 0)
                    continue;

                filled++;
                red += image.Rgba[i];
                green += image.Rgba[i + 1];
                blue += image.Rgba[i + 2];
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
        }

        if (filled == 0)
            return $"{label}: art is fully transparent. Role: {role}";

        int boxWidth = maxX - minX + 1;
        int boxHeight = maxY - minY + 1;
        double fill = 100.0 * filled / (boxWidth * boxHeight);
        int midX = (minX + maxX) / 2;
        int midY = (minY + maxY) / 2;

        double Half(int fromX, int toX, int fromY, int toY)
        {
            int total = 0, opaque = 0;
            for (int y = fromY; y <= toY; y++)
            {
                for (int x = fromX; x <= toX; x++)
                {
                    total++;
                    if (image.Rgba[(y * image.Width + x) * 4 + 3] != 0)
                        opaque++;
                }
            }

            return total == 0 ? 0 : 100.0 * opaque / total;
        }

        return string.Create(Invariant, $"{label}: art {image.Width}x{image.Height}, box {boxWidth}x{boxHeight}, filled {filled} px ({fill:F0}% of box)\n") +
            string.Create(Invariant, $"  half fill: left {Half(minX, midX, minY, maxY):F0}%, right {Half(midX + 1, maxX, minY, maxY):F0}%, top {Half(minX, maxX, minY, midY):F0}%, bottom {Half(minX, maxX, midY + 1, maxY):F0}%\n") +
            string.Create(Invariant, $"  average color RGB({red / filled},{green / filled},{blue / filled})\n  Role: {role}");
    }

    private static string ResolveRoleFile(string? roleFilePath)
    {
        if (string.IsNullOrWhiteSpace(roleFilePath))
            return Path.Combine(AppContext.BaseDirectory, "TileRoles.txt");

        PathGuard.RequireFullyQualified(roleFilePath);
        return roleFilePath;
    }

    private static (List<RoleRule> Rules, string? Error) Load(string path)
    {
        if (!File.Exists(path))
            return ([], $"Role file not found: {path}");

        if (new FileInfo(path).Length > MaxRoleFileBytes)
            return ([], $"Role file is larger than 1 MB: {path}");

        var rules = new List<RoleRule>();
        int lineNumber = 0;
        foreach (var raw in File.ReadAllLines(path))
        {
            lineNumber++;
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length < 3)
                return Fail("expected 'kind | ids | role | note'.");

            bool isStatic = parts[0].Equals("static", StringComparison.OrdinalIgnoreCase);
            if (!isStatic && !parts[0].Equals("land", StringComparison.OrdinalIgnoreCase))
                return Fail("kind must be 'land' or 'static'.");

            var range = parts[1].Split('-', 2, StringSplitOptions.TrimEntries);
            if (!TryNumber(range[0], out int from) || !TryNumber(range[^1], out int to))
                return Fail($"bad id or range '{parts[1]}'.");

            rules.Add(new RoleRule(isStatic, from, to, parts[2], parts.Length > 3 ? parts[3] : string.Empty));
        }

        return (rules, null);

        (List<RoleRule>, string?) Fail(string reason)
            => ([], string.Create(Invariant, $"{path} line {lineNumber}: {reason}"));
    }

    private static bool TryNumber(string text, out int value) =>
        text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, Invariant, out value)
            : int.TryParse(text, NumberStyles.Integer, Invariant, out value);

    /// <summary>The last matching rule wins.</summary>
    private static string? RoleOf(List<RoleRule> rules, bool isStatic, int id)
        => rules.FindLast(r => r.IsStatic == isStatic && id >= r.From && id <= r.To)?.Role;

    private static void Count(
        List<RoleRule> rules,
        bool isStatic,
        int id,
        SortedDictionary<string, int> roleCounts,
        SortedDictionary<int, int> unlisted)
    {
        string? role = RoleOf(rules, isStatic, id);
        if (role is null)
        {
            unlisted[id] = unlisted.GetValueOrDefault(id) + 1;
            return;
        }

        string key = (isStatic ? "static:" : "land:") + role;
        roleCounts[key] = roleCounts.GetValueOrDefault(key) + 1;
    }

    private static (string Name, bool Wet) DescribeStatic(string tileDataFilePath, int id)
    {
        try
        {
            var detail = TileDataReader.GetItemDetail(tileDataFilePath, StaticArtOffset + id);
            return (detail.Name, detail.Flags.HasFlag(TileFlag.Wet));
        }
        catch (ArgumentOutOfRangeException)
        {
            return ("(not in tiledata)", false);
        }
    }
}
