using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Static problem finder and a simple walkability check. Read-only.</summary>
[McpServerToolType]
internal static class MapStaticsTools
{
    private const int StaticArtOffset = 0x4000;
    private const int BuriedThreshold = 10;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Finds static problems in a map region (max 512x512): duplicate statics (same ID/X/Y/Z), statics buried 10+ Z below the land, and static IDs with no tiledata entry. Read-only.")]
    public static string FindStaticProblems(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles.")] int width,
        [Description("Region height in tiles.")] int height,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to the map file. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0,
        [Description("Max problems to list, 1 to 500 (default 50).")] int maxResults = 50)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);

        if (MapSource.IsBadArea(width, height))
            return MapSource.AreaError;

        if (MapSource.IsBadMaxResults(maxResults))
            return MapSource.MaxResultsError;

        if (!File.Exists(tileDataFilePath))
            return "tiledata.mul not found: " + tileDataFilePath;

        if (!MapSource.TryResolve(facet, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, true, out var source, out var error))
            return error;

        try
        {
            var known = TileDataReader.ReadAll(tileDataFilePath).Where(t => t.IsStaticItem).Select(t => t.TileId).ToHashSet();
            long tiles = 0, statics = 0, duplicates = 0, buried = 0, unknown = 0;
            var lines = new List<string>();
            void Add(string line)
            {
                if (lines.Count < maxResults)
                    lines.Add(line);
            }

            foreach (var t in MapCoordinateReader.EnumerateRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, width, height))
            {
                tiles++;
                var seen = new HashSet<(int, int)>();
                foreach (var s in t.Statics)
                {
                    statics++;
                    if (!seen.Add((s.TileId, s.Z)))
                    {
                        duplicates++;
                        Add(string.Create(Invariant, $"({t.X},{t.Y}): duplicate static 0x{s.TileId:X4} at Z {s.Z}"));
                    }

                    if (s.Z <= t.LandZ - BuriedThreshold)
                    {
                        buried++;
                        Add(string.Create(Invariant, $"({t.X},{t.Y}): static 0x{s.TileId:X4} Z {s.Z} buried under land Z {t.LandZ}"));
                    }

                    if (!known.Contains(StaticArtOffset + s.TileId))
                    {
                        unknown++;
                        Add(string.Create(Invariant, $"({t.X},{t.Y}): static 0x{s.TileId:X4} has no tiledata entry"));
                    }
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Checked {tiles} tiles, {statics} statics in ({x},{y}) {width}x{height}: {duplicates} duplicates, {buried} buried, {unknown} unknown IDs.");
            foreach (var line in lines)
                sb.AppendLine(Invariant, $"  {line}");

            long total = duplicates + buried + unknown;
            if (total > lines.Count)
                sb.AppendLine(Invariant, $"  ... {total - lines.Count} more not listed");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to find static problems: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Simple walkability check for a map region (max 512x512). A tile is blocked if its land is Impassable or Wet (water), or a static within 16 Z above the land is Impassable and not a Surface, or has no tiledata entry. Heuristic, not the server's exact movement rules. Read-only.")]
    public static string CheckWalkability(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles.")] int width,
        [Description("Region height in tiles.")] int height,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to the map file. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0,
        [Description("Max blocked tiles to list, 1 to 500 (default 30).")] int maxResults = 30)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);

        if (MapSource.IsBadArea(width, height))
            return MapSource.AreaError;

        if (MapSource.IsBadMaxResults(maxResults))
            return MapSource.MaxResultsError;

        if (!File.Exists(tileDataFilePath))
            return "tiledata.mul not found: " + tileDataFilePath;

        if (!MapSource.TryResolve(facet, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, true, out var source, out var error))
            return error;

        try
        {
            var checker = new TileBlockChecker(tileDataFilePath);
            long tiles = 0, walkable = 0, water = 0, landBlocked = 0, staticBlocked = 0;
            var lines = new List<string>();
            foreach (var t in MapCoordinateReader.EnumerateRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, width, height))
            {
                tiles++;
                var (block, reason) = checker.Check(t);
                switch (block)
                {
                    case TileBlock.None:
                        walkable++;
                        continue;
                    case TileBlock.Water:
                        water++;
                        break;
                    case TileBlock.Land:
                        landBlocked++;
                        break;
                    default:
                        staticBlocked++;
                        break;
                }

                if (lines.Count < maxResults)
                    lines.Add(string.Create(Invariant, $"({t.X},{t.Y}): blocked by {reason}"));
            }

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"{tiles} tiles in ({x},{y}) {width}x{height}: {walkable} walkable, {water} water, {landBlocked} impassable land, {staticBlocked} blocked by statics.");
            foreach (var line in lines)
                sb.AppendLine(Invariant, $"  {line}");

            long blocked = tiles - walkable;
            if (blocked > lines.Count)
                sb.AppendLine(Invariant, $"  ... {blocked - lines.Count} more not listed");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to check walkability: {ex.Message}";
        }
    }
}

internal enum TileBlock
{
    None,
    Water,
    Land,
    Static,
}

/// <summary>Decides what blocks a tile, caching tiledata flags for one tool call.</summary>
internal sealed class TileBlockChecker(string tileDataFilePath)
{
    private const int StaticArtOffset = 0x4000;
    private const int StandHeight = 16;

    private readonly Dictionary<int, TileFlag> _land = [];
    private readonly Dictionary<int, TileFlag?> _items = [];

    public (TileBlock Block, string Reason) Check(MapCoordinateInfo tile)
    {
        var land = LandFlags(tile.LandTileId);
        if (land.HasFlag(TileFlag.Wet))
            return (TileBlock.Water, "water");

        if (land.HasFlag(TileFlag.Impassable))
            return (TileBlock.Land, string.Create(CultureInfo.InvariantCulture, $"impassable land 0x{tile.LandTileId:X4}"));

        foreach (var s in tile.Statics)
        {
            if (s.Z < tile.LandZ || s.Z > tile.LandZ + StandHeight)
                continue;

            var flags = ItemFlags(s.TileId);
            if (flags is null)
                return (TileBlock.Static, string.Create(CultureInfo.InvariantCulture, $"static 0x{s.TileId:X4} at Z {s.Z} (no tiledata entry)"));

            if (flags.Value.HasFlag(TileFlag.Impassable) && !flags.Value.HasFlag(TileFlag.Surface))
                return (TileBlock.Static, string.Create(CultureInfo.InvariantCulture, $"static 0x{s.TileId:X4} at Z {s.Z}"));
        }

        return (TileBlock.None, string.Empty);
    }

    private TileFlag LandFlags(int id)
    {
        if (!_land.TryGetValue(id, out var flags))
            _land[id] = flags = TileDataReader.GetLandDetail(tileDataFilePath, id).Flags;

        return flags;
    }

    private TileFlag? ItemFlags(int id)
    {
        if (_items.TryGetValue(id, out var cached))
            return cached;

        TileFlag? flags;
        try
        {
            flags = TileDataReader.GetItemDetail(tileDataFilePath, StaticArtOffset + id).Flags;
        }
        catch (ArgumentOutOfRangeException)
        {
            flags = null;
        }

        _items[id] = flags;
        return flags;
    }
}
