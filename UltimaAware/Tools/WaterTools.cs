using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Water diagnostics. Water is decided from tiledata's Wet flag, not from fixed tile IDs, so
/// custom maps work. Never writes to map or patch files.
/// </summary>
[McpServerToolType]
internal static class WaterTools
{
    private const int HighestWaterZ = 120;
    private const int LandIdMask = 0x3FFF;
    private const int StaticArtOffset = 0x4000;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly string[] BucketNames =
        ["below water", "level (0)", "1-4 above", "5 above", "6-9 above", "10-24 above", "25+ above (cliff)"];

    [McpServerTool]
    [Description("Finds water (tiledata Wet land tiles = deep water, plus any land tile under a Wet static = shallow bed) that touches non-water land in a map region. Lists tile ID, world X/Y, Z and touching shore tile IDs, and summarises coast heights (shore Z minus water Z) because coast heights vary by design. Only fault flagged: a water surface outside -120..120. Read-only; optional CSV to a separate output folder.")]
    public static string FindDeepWaterNearShore(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles (max area 512x512).")] int width,
        [Description("Region height in tiles (max area 512x512).")] int height,
        [Description("Facet (map) number: 0-5 are the defaults, higher is a custom map. If given, map and statics paths are filled in from the saved UO folder.")] int? facet = null,
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Full path to tiledata.mul. Not needed when the saved UO folder has one.")] string? tileDataFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250. Required when facet is not given.")] int facetWidthBlocks = 0,
        [Description("Only list shore tiles whose land is at least this many z above the water surface (0 = list all). A filter, not a fault.")] int stepThreshold = 0,
        [Description("Max shore tiles to list, 1 to 500.")] int maxResults = 60,
        [Description("Optional full path of a folder to write a CSV of every hit into (must not be the map folder).")] string? outputFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(tileDataFilePath))
            PathGuard.RequireFullyQualified(tileDataFilePath);

        if (!string.IsNullOrWhiteSpace(outputFolder))
            PathGuard.RequireFullyQualified(outputFolder);

        if (MapSource.IsBadArea(width, height))
            return MapSource.AreaError;

        if (MapSource.IsBadMaxResults(maxResults))
            return MapSource.MaxResultsError;

        if (x < 0 || y < 0)
            return "x and y must be 0 or greater.";

        if (!facet.HasValue && facetWidthBlocks <= 0)
            return "facetWidthBlocks is required when no facet number is given.";

        if (string.IsNullOrWhiteSpace(tileDataFilePath))
        {
            var uoDirectory = DirectoryService.LoadSavedDirectory();
            if (string.IsNullOrWhiteSpace(uoDirectory))
                return "Give the tiledata.mul path, or save the UO folder first.";

            tileDataFilePath = Path.Combine(uoDirectory, "tiledata.mul");
        }

        if (!File.Exists(tileDataFilePath))
            return "tiledata.mul not found: " + tileDataFilePath;

        if (!MapSource.TryResolve(facet, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, 0, 0, true, out var source, out var error))
            return error;

        try
        {
            int mapWidth = source.WidthBlocks * 8;
            int mapHeight = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, source.WidthBlocks) * 8;
            if (x > mapWidth - width || y > mapHeight - height)
                return string.Create(Invariant, $"Region is outside the map: valid X 0-{mapWidth - 1}, Y 0-{mapHeight - 1}.");

            // One extra ring of tiles for the neighbor checks, clipped at the map edge.
            int left = Math.Max(0, x - 1);
            int top = Math.Max(0, y - 1);
            int readWidth = Math.Min(mapWidth, x + width + 1) - left;
            int readHeight = Math.Min(mapHeight, y + height + 1) - top;
            var cells = MapCoordinateReader.GetRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, left, top, readWidth, readHeight);

            var tiles = new TileCache(tileDataFilePath);
            var water = cells.ConvertAll(tiles.WaterAt);

            var heightBuckets = new int[BucketNames.Length];
            var deepCounts = new SortedDictionary<int, int>();
            var bedCounts = new SortedDictionary<int, int>();
            var shoreCounts = new SortedDictionary<int, int>();
            var hits = new List<string>();
            var csv = string.IsNullOrWhiteSpace(outputFolder) ? null : new StringBuilder().AppendLine("x,y,waterTileId,waterZ,shoreTileIds,problem");
            int waterTotal = 0, shoreHits = 0, problems = 0;

            for (int wy = y; wy < y + height; wy++)
            {
                for (int wx = x; wx < x + width; wx++)
                {
                    int column = wx - left;
                    int row = wy - top;
                    if (water[row * readWidth + column] is not { } here)
                        continue;

                    var cell = cells[row * readWidth + column];
                    waterTotal++;
                    var counts = here.IsBed ? bedCounts : deepCounts;
                    counts[cell.LandTileId] = counts.GetValueOrDefault(cell.LandTileId) + 1;

                    var shore = new SortedSet<int>();
                    int maxStep = int.MinValue;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = column + dx;
                            int ny = row + dy;
                            if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= readWidth || ny >= readHeight)
                                continue;

                            if (water[ny * readWidth + nx] is not null)
                                continue;

                            var neighbor = cells[ny * readWidth + nx];
                            shore.Add(neighbor.LandTileId);
                            maxStep = Math.Max(maxStep, neighbor.LandZ - here.SurfaceZ);
                        }
                    }

                    if (shore.Count == 0)
                        continue;

                    shoreHits++;
                    foreach (int id in shore)
                        shoreCounts[id] = shoreCounts.GetValueOrDefault(id) + 1;

                    heightBuckets[Bucket(maxStep)]++;
                    string problem = Math.Abs(here.SurfaceZ) > HighestWaterZ
                        ? string.Create(Invariant, $"water surface Z {here.SurfaceZ} is outside -120..120 (hard limit 127)")
                        : string.Empty;
                    if (problem.Length > 0)
                        problems++;

                    string shoreText = string.Join('/', shore);
                    csv?.AppendLine(Invariant, $"{wx},{wy},{cell.LandTileId},{cell.LandZ},{shoreText},{problem}");
                    if (hits.Count < maxResults && (stepThreshold <= 0 || maxStep >= stepThreshold))
                    {
                        string flag = problem.Length > 0 ? "  <-- " + problem : string.Empty;
                        hits.Add(string.Create(Invariant, $"  ({wx},{wy}) water {cell.LandTileId} z={cell.LandZ} touches shore tiles [{shoreText}]{flag}"));
                    }
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Region ({x},{y}) {width}x{height}: {waterTotal} water tiles (deep land + shallow beds), {shoreHits} touch non-water land, {problems} with a water surface outside -120..120.");
            sb.AppendLine("Coast height (shore Z minus water Z) per shore-touching water tile: " + string.Join(", ", BucketNames.Select((name, i) => string.Create(Invariant, $"{name} x{heightBuckets[i]}"))));
            sb.AppendLine("Deep water land tile IDs (Wet flag, no static): " + Totals(deepCounts));
            sb.AppendLine("Shallow-water beds (land tile under a water static): " + Totals(bedCounts));
            sb.AppendLine("Shore tile IDs touched: " + string.Join(", ", shoreCounts.Select(k => string.Create(Invariant, $"{k.Key} '{tiles.Land(k.Key).Name}' x{k.Value}"))));
            foreach (var hit in hits)
                sb.AppendLine(hit);

            if (shoreHits > hits.Count)
                sb.AppendLine(Invariant, $"  ... {shoreHits - hits.Count} more not shown.");

            if (csv is not null)
                sb.AppendLine(WriteCsv(outputFolder!, source.MapFile, string.Create(Invariant, $"waterShore_{x}_{y}_{width}x{height}.csv"), csv.ToString()));

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to scan for water: {ex.Message}";
        }
    }

    private static int Bucket(int step) => step switch
    {
        < 0 => 0,
        0 => 1,
        < 5 => 2,
        5 => 3,
        < 10 => 4,
        < 25 => 5,
        _ => 6,
    };

    private static string Totals(SortedDictionary<int, int> counts)
        => string.Join(", ", counts.Select(k => string.Create(Invariant, $"{k.Key}x{k.Value}")));

    private static string WriteCsv(string outputFolder, string mapFile, string fileName, string content)
    {
        string mapDirectory = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Path.GetFullPath(mapFile))!);
        string outputDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputFolder));
        if (string.Equals(outputDirectory, mapDirectory, StringComparison.OrdinalIgnoreCase))
            return "CSV NOT written: output folder must differ from the map folder.";

        Directory.CreateDirectory(outputDirectory);
        string file = Path.Combine(outputDirectory, fileName);
        File.WriteAllText(file, content);
        return "CSV written: " + file;
    }

    /// <summary>A water tile: the Z of its surface, and whether it is a bed under a water static.</summary>
    private readonly record struct WaterCell(int SurfaceZ, bool IsBed);

    /// <summary>Tiledata lookups, each read once per call.</summary>
    private sealed class TileCache(string tileDataFilePath)
    {
        private readonly Dictionary<int, LandTileDetail> _land = [];
        private readonly Dictionary<int, bool> _wetStatics = [];

        public LandTileDetail Land(int id)
        {
            if (!_land.TryGetValue(id, out var detail))
                _land[id] = detail = TileDataReader.GetLandDetail(tileDataFilePath, id & LandIdMask);

            return detail;
        }

        public WaterCell? WaterAt(MapCoordinateInfo tile)
        {
            if (Land(tile.LandTileId).Flags.HasFlag(TileFlag.Wet))
                return new WaterCell(tile.LandZ, IsBed: false);

            int? surface = null;
            foreach (var s in tile.Statics)
            {
                if (IsWetStatic(s.TileId))
                    surface = Math.Max(surface ?? s.Z, s.Z);
            }

            return surface is int z ? new WaterCell(z, IsBed: true) : null;
        }

        private bool IsWetStatic(int id)
        {
            if (_wetStatics.TryGetValue(id, out var wet))
                return wet;

            try
            {
                wet = TileDataReader.GetItemDetail(tileDataFilePath, StaticArtOffset + id).Flags.HasFlag(TileFlag.Wet);
            }
            catch (ArgumentOutOfRangeException)
            {
                // A static with no tiledata entry cannot be shown to be water.
                wet = false;
            }

            _wetStatics[id] = wet;
            return wet;
        }
    }
}
