using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Region rendering, land height and transition diagnostics for map editing. Game files are only read.</summary>
[McpServerToolType]
internal static class MapEditorTools
{
    private const int MaxRegion = 96;
    private const int MaxLineLimit = 500;
    private const int MaxCliffThreshold = 255;
    private const string MaxLinesError = "maxLines must be between 1 and 500.";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private const int HalfTile = 22; // half of the 44 px land diamond
    private const int PixelsPerZ = 4;
    private const int StaticArtOffset = 0x4000;

    [McpServerTool]
    [Description("Renders an isometric PNG of a map region (land + statics, max 96x96 tiles) with classic artidx.mul/art.mul. Land is placed by Z (4 px per Z); statics sit on their tile, sorted by x+y, z, land first. Hues are not applied. Writes only the PNG.")]
    public static string RenderMapRegion(
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop.")] string mapFilePath,
        [Description("Full path to staticsN.mul.")] string staticsMulFilePath,
        [Description("Full path to staidxN.mul.")] string staIdxMulFilePath,
        [Description("Full path to artidx.mul.")] string artIdxFilePath,
        [Description("Full path to art.mul.")] string artMulFilePath,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks,
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles (max 96).")] int width,
        [Description("Region height in tiles (max 96).")] int height,
        [Description("Full .png path, or a bare file name for uoaExport\\Map. Default region_<x>_<y>_<w>x<h>.png.")] string? outputPngPath = null)
    {
        string[] inputs = [mapFilePath, staticsMulFilePath, staIdxMulFilePath, artIdxFilePath, artMulFilePath];
        foreach (var file in inputs)
            PathGuard.RequireFullyQualified(file);

        foreach (var file in inputs)
        {
            if (!File.Exists(file))
                return "File not found: " + file;
        }

        if (width < 1 || height < 1 || width > MaxRegion || height > MaxRegion)
            return "Width/height must be 1-96.";

        if (x < 0 || y < 0)
            return "x and y must be 0 or greater.";

        if (facetWidthBlocks <= 0)
            return "facetWidthBlocks must be between 1 and 1250.";

        if (!MapSource.TryResolve(null, mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, 0, 0, true, out var source, out var error))
            return error;

        var path = ExportPathResolver.Resolve(outputPngPath, string.Create(Invariant, $"region_{x}_{y}_{width}x{height}.png"), "Map");

        try
        {
            var cells = MapCoordinateReader.GetRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, width, height);
            var sprites = PlaceSprites(cells, x, y, artIdxFilePath, artMulFilePath);
            if (sprites.Count == 0)
                return "Nothing to draw in that region.";

            int minX = sprites.Min(s => s.Left);
            int minY = sprites.Min(s => s.Top);
            int canvasWidth = sprites.Max(s => s.Left + s.Image.Width) - minX;
            int canvasHeight = sprites.Max(s => s.Top + s.Image.Height) - minY;
            PngImageWriter.RequirePixelLimit(canvasWidth, canvasHeight);

            var canvas = new byte[canvasWidth * canvasHeight * 4];
            foreach (var sprite in sprites.OrderBy(s => s.Depth).ThenBy(s => s.Z).ThenBy(s => s.Layer))
                DrawImage(canvas, canvasWidth, sprite.Image, sprite.Left - minX, sprite.Top - minY);

            PngImageWriter.SaveRgbaAsPng(canvas, canvasWidth, canvasHeight, path);
            return string.Create(Invariant, $"Rendered region ({x},{y}) {width}x{height} -> {canvasWidth}x{canvasHeight}px, {sprites.Count} sprites, to: {path}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to render region: {ex.Message}";
        }
    }

    private sealed record Sprite(int Depth, int Z, int Layer, ArtImage Image, int Left, int Top);

    // Where each land diamond and static goes, before the canvas size is known.
    private static List<Sprite> PlaceSprites(List<MapCoordinateInfo> cells, int x, int y, string artIdxFilePath, string artMulFilePath)
    {
        var images = new Dictionary<int, ArtImage?>();
        ArtImage? Art(int id)
        {
            if (!images.TryGetValue(id, out var image))
                images[id] = image = ArtReader.GetArtTileMul(artIdxFilePath, artMulFilePath, id);

            return image;
        }

        var sprites = new List<Sprite>();
        foreach (var cell in cells)
        {
            int dx = cell.X - x;
            int dy = cell.Y - y;
            int screenX = (dx - dy) * HalfTile;
            int screenY = (dx + dy) * HalfTile;

            var land = Art(cell.LandTileId);
            if (land is not null)
                sprites.Add(new Sprite(dx + dy, cell.LandZ, 0, land, screenX, screenY - cell.LandZ * PixelsPerZ));

            int layer = 1;
            foreach (var item in cell.Statics)
            {
                var image = Art(StaticArtOffset + item.TileId);
                if (image is null)
                    continue;

                int left = screenX + HalfTile - image.Width / 2;
                int top = screenY + HalfTile - image.Height - item.Z * PixelsPerZ;
                sprites.Add(new Sprite(dx + dy, item.Z, layer++, image, left, top));
            }
        }

        return sprites;
    }

    // Copies every pixel that is not transparent.
    private static void DrawImage(byte[] canvas, int canvasWidth, ArtImage image, int left, int top)
    {
        for (int row = 0; row < image.Height; row++)
        {
            for (int column = 0; column < image.Width; column++)
            {
                int from = (row * image.Width + column) * 4;
                if (image.Rgba[from + 3] != 0)
                    image.Rgba.AsSpan(from, 4).CopyTo(canvas.AsSpan(((top + row) * canvasWidth + left + column) * 4));
            }
        }
    }

    [McpServerTool]
    [Description("Finds land tiles in a region that will render wrongly because of height: a SLOPED tile (corner Zs differ) whose tiledata TextureId is 0 can only be drawn as a flat art diamond, leaving gaps or overlaps (broken transition triangles). Also reports steep steps (>= cliffThreshold). Read-only.")]
    public static string FindHeightProblems(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles (max 96).")] int width,
        [Description("Region height in tiles (max 96).")] int height,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250. Required when facet is not given.")] int facetWidthBlocks = 0,
        [Description("Z step considered a cliff, 1 to 255.")] int cliffThreshold = 20,
        [Description("Max lines to return, 1 to 500.")] int maxLines = 100)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);

        if (cliffThreshold < 1 || cliffThreshold > MaxCliffThreshold)
            return "cliffThreshold must be between 1 and 255.";

        if (maxLines < 1 || maxLines > MaxLineLimit)
            return MaxLinesError;

        if (!File.Exists(tileDataFilePath))
            return "tiledata.mul not found: " + tileDataFilePath;

        if (!TryReadRegion(x, y, width, height, facet, mapFilePath, facetWidthBlocks, out var region, out var error))
            return error;

        try
        {
            var textures = new Dictionary<int, int>();
            var sb = new StringBuilder();
            int noTextureSlopes = 0, cliffs = 0, listed = 0;
            foreach (var (tile, right, left, bottom) in region.Tiles())
            {
                int min = Math.Min(Math.Min(tile.LandZ, right.LandZ), Math.Min(left.LandZ, bottom.LandZ));
                int max = Math.Max(Math.Max(tile.LandZ, right.LandZ), Math.Max(left.LandZ, bottom.LandZ));
                if (min == max)
                    continue;

                if (!textures.TryGetValue(tile.LandTileId, out var texture))
                    textures[tile.LandTileId] = texture = TileDataReader.GetLandDetail(tileDataFilePath, tile.LandTileId).TextureId;

                bool noTexture = texture == 0;
                bool cliff = max - min >= cliffThreshold;
                if (noTexture)
                    noTextureSlopes++;
                if (cliff)
                    cliffs++;
                if (!noTexture && !cliff)
                    continue;
                if (listed++ >= maxLines)
                    continue;

                sb.Append(Invariant, $"({tile.X},{tile.Y}) id=0x{tile.LandTileId:X4} Z[{tile.LandZ},{right.LandZ},{left.LandZ},{bottom.LandZ}] \u0394{max - min}");
                if (noTexture)
                    sb.Append(" NO-TEXTURE-ON-SLOPE");
                if (cliff)
                    sb.Append(" CLIFF");
                sb.AppendLine();
            }

            string header = string.Create(Invariant, $"Region ({x},{y}) {width}x{height}: sloped-without-texture={noTextureSlopes}, cliffs(>= {cliffThreshold})={cliffs}, listed={Math.Min(listed, maxLines)}/{listed}");
            return header + Environment.NewLine + sb;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to find height problems: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Diagnoses land transitions in a map region. For each listed land tile gives its four corner Z values (top=this, right=x+1, left=y+1, bottom=x+1,y+1), whether it is flat, slope size, and neighbor tile-ID differences (where transition triangles are needed). Only non-flat tiles or tile-ID boundaries are listed. Optional tiledata path adds texture IDs. Read-only.")]
    public static string DiagnoseLandTransitions(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles (max 96).")] int width,
        [Description("Region height in tiles (max 96).")] int height,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250. Required when facet is not given.")] int facetWidthBlocks = 0,
        [Description("Optional full path to tiledata.mul for texture IDs.")] string? tileDataFilePath = null,
        [Description("Max lines to return, 1 to 500.")] int maxLines = 200)
    {
        bool useTileData = !string.IsNullOrWhiteSpace(tileDataFilePath);
        if (useTileData)
            PathGuard.RequireFullyQualified(tileDataFilePath!);

        if (maxLines < 1 || maxLines > MaxLineLimit)
            return MaxLinesError;

        if (useTileData && !File.Exists(tileDataFilePath))
            return "tiledata.mul not found: " + tileDataFilePath;

        if (!TryReadRegion(x, y, width, height, facet, mapFilePath, facetWidthBlocks, out var region, out var error))
            return error;

        try
        {
            var textures = new Dictionary<int, string>();
            var sb = new StringBuilder();
            int listed = 0, flat = 0, sloped = 0, boundaries = 0;
            foreach (var (tile, right, left, bottom) in region.Tiles())
            {
                bool isFlat = tile.LandZ == right.LandZ && tile.LandZ == left.LandZ && tile.LandZ == bottom.LandZ;
                bool boundary = tile.LandTileId != right.LandTileId || tile.LandTileId != left.LandTileId || tile.LandTileId != bottom.LandTileId;
                if (isFlat)
                    flat++;
                else
                    sloped++;
                if (boundary)
                    boundaries++;
                if (isFlat && !boundary)
                    continue;
                if (listed++ >= maxLines)
                    continue;

                string textureText = string.Empty;
                if (useTileData && !textures.TryGetValue(tile.LandTileId, out textureText!))
                {
                    int texture = TileDataReader.GetLandDetail(tileDataFilePath!, tile.LandTileId).TextureId;
                    textureText = texture != 0 ? string.Create(Invariant, $" tex={texture}") : string.Empty;
                    textures[tile.LandTileId] = textureText;
                }

                int min = Math.Min(Math.Min(tile.LandZ, right.LandZ), Math.Min(left.LandZ, bottom.LandZ));
                int max = Math.Max(Math.Max(tile.LandZ, right.LandZ), Math.Max(left.LandZ, bottom.LandZ));
                sb.Append(Invariant, $"({tile.X},{tile.Y}) id=0x{tile.LandTileId:X4}{textureText} Z[top={tile.LandZ} right={right.LandZ} left={left.LandZ} bottom={bottom.LandZ}] ");
                sb.Append(isFlat ? "flat" : string.Create(Invariant, $"slope \u0394{max - min}"));
                if (boundary)
                    sb.Append(Invariant, $" | ids right=0x{right.LandTileId:X4} left=0x{left.LandTileId:X4} bottom=0x{bottom.LandTileId:X4}");
                sb.AppendLine();
            }

            string header = string.Create(Invariant, $"Region ({x},{y}) {width}x{height}: flat={flat}, sloped={sloped}, id-boundaries={boundaries}, listed={Math.Min(listed, maxLines)}/{listed}");
            return header + Environment.NewLine + sb;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to diagnose region: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Analyzes a map region and reports what information is still MISSING to fix transition problems: distinct land tiles (name, texture ID, art present, slope counts), sloped tiles lacking textures, Z-step patterns, tile-type boundary pairs, plus a checklist of questions only the user can answer. Read-only.")]
    public static string ReportMissingTransitionInfo(
        [Description("Region start X.")] int x,
        [Description("Region start Y.")] int y,
        [Description("Region width in tiles (max 96).")] int width,
        [Description("Region height in tiles (max 96).")] int height,
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Full path to artidx.mul.")] string artIdxFilePath,
        [Description("Full path to art.mul.")] string artMulFilePath,
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to mapN.mul or mapNLegacyMUL.uop. Not needed when facet is given.")] string? mapFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250. Required when facet is not given.")] int facetWidthBlocks = 0)
    {
        string[] dataFiles = [tileDataFilePath, artIdxFilePath, artMulFilePath];
        foreach (var file in dataFiles)
            PathGuard.RequireFullyQualified(file);

        foreach (var file in dataFiles)
        {
            if (!File.Exists(file))
                return "File not found: " + file;
        }

        if (!TryReadRegion(x, y, width, height, facet, mapFilePath, facetWidthBlocks, out var region, out var error))
            return error;

        try
        {
            var counts = new Dictionary<int, int>();
            var slopeCounts = new Dictionary<int, int>();
            var zSteps = new Dictionary<string, int>();
            var pairs = new Dictionary<(int Low, int High), int>();

            foreach (var (tile, right, left, bottom) in region.Tiles())
            {
                counts[tile.LandTileId] = counts.GetValueOrDefault(tile.LandTileId) + 1;
                if (!(tile.LandZ == right.LandZ && tile.LandZ == left.LandZ && tile.LandZ == bottom.LandZ))
                    slopeCounts[tile.LandTileId] = slopeCounts.GetValueOrDefault(tile.LandTileId) + 1;

                if (tile.LandZ != right.LandZ)
                {
                    var step = string.Create(Invariant, $"{tile.LandZ}->{right.LandZ}");
                    zSteps[step] = zSteps.GetValueOrDefault(step) + 1;
                }

                AddPair(pairs, tile.LandTileId, right.LandTileId);
                AddPair(pairs, tile.LandTileId, left.LandTileId);
            }

            var info = new Dictionary<int, (string Name, int Texture, bool HasArt)>();
            foreach (var id in counts.Keys.Concat(pairs.Keys.SelectMany(p => new[] { p.Low, p.High })).Distinct())
            {
                var detail = TileDataReader.GetLandDetail(tileDataFilePath, id);
                var art = ArtReader.GetArtTileMul(artIdxFilePath, artMulFilePath, id);
                info[id] = (detail.Name, detail.TextureId, art is not null);
            }

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"== Region ({x},{y}) {width}x{height} ==");
            sb.AppendLine(Invariant, $"Distinct land tiles: {counts.Count}");
            foreach (var kv in counts.OrderByDescending(k => k.Value).Take(25))
            {
                var tile = info[kv.Key];
                sb.AppendLine(Invariant, $"  0x{kv.Key:X4} \"{tile.Name}\" tex={tile.Texture} art={(tile.HasArt ? "yes" : "NO")} count={kv.Value} sloped={slopeCounts.GetValueOrDefault(kv.Key)}");
            }

            sb.AppendLine("Most common horizontal Z steps (from->to: count):");
            foreach (var kv in zSteps.OrderByDescending(k => k.Value).Take(10))
                sb.AppendLine(Invariant, $"  {kv.Key}: {kv.Value}");

            sb.AppendLine("Most common tile-type boundary pairs:");
            foreach (var kv in pairs.OrderByDescending(k => k.Value).Take(15))
                sb.AppendLine(Invariant, $"  0x{kv.Key.Low:X4} | 0x{kv.Key.High:X4}: {kv.Value}");

            sb.AppendLine();
            sb.AppendLine("== MISSING / UNVERIFIED (measured from your files) ==");
            int item = 0;
            foreach (var kv in info.Where(k => !k.Value.HasArt))
                sb.AppendLine(Invariant, $"  [{++item}] Tile 0x{kv.Key:X4} is used but has NO art in art.mul.");
            foreach (var kv in slopeCounts.Where(k => info[k.Key].Texture == 0))
                sb.AppendLine(Invariant, $"  [{++item}] Tile 0x{kv.Key:X4} \"{info[kv.Key].Name}\" is sloped {kv.Value}x but has no texture ID, so it can only draw flat.");
            foreach (var kv in info.Where(k => string.IsNullOrWhiteSpace(k.Value.Name)))
                sb.AppendLine(Invariant, $"  [{++item}] Tile 0x{kv.Key:X4} has no name in tiledata (purpose unknown).");
            if (item == 0)
                sb.AppendLine("  (none found)");

            sb.AppendLine();
            sb.AppendLine("== MISSING (only you can tell me) ==");
            sb.AppendLine("  Q1. Which exact coordinate looks broken, and what does the client draw there (gap, overlap, wrong colour, wrong edge)?");
            sb.AppendLine("  Q2. Are the Z terraces (e.g. the repeating step pattern above) intentional?");
            sb.AppendLine("  Q3. For each boundary pair above, which tile IDs are the intended transition pieces?");
            sb.AppendLine("  Q4. What does MapCreator do when it compiles overlapping tiles: which tile wins, and does it write Z for the transition tile?");
            sb.AppendLine("  Q5. Which client build is used, and does it draw sloped land from texmaps (texture ID) or flat art?");
            sb.AppendLine(Invariant, $"  Q6. Is {Path.GetFileName(region.MapFile)} the file under test, and is MapCreator's source map available for comparison?");
            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to report transition info: {ex.Message}";
        }
    }

    private static void AddPair(Dictionary<(int Low, int High), int> pairs, int first, int second)
    {
        if (first == second)
            return;

        var key = (Math.Min(first, second), Math.Max(first, second));
        pairs[key] = pairs.GetValueOrDefault(key) + 1;
    }

    private static bool TryReadRegion(
        int x,
        int y,
        int width,
        int height,
        int? facet,
        string? mapFilePath,
        int facetWidthBlocks,
        [NotNullWhen(true)] out CornerRegion? region,
        out string error)
    {
        region = null;
        if (!string.IsNullOrWhiteSpace(mapFilePath))
            PathGuard.RequireFullyQualified(mapFilePath);

        if (width < 1 || height < 1 || width > MaxRegion || height > MaxRegion)
        {
            error = "Width/height must be 1-96.";
            return false;
        }

        if (x < 0 || y < 0)
        {
            error = "x and y must be 0 or greater.";
            return false;
        }

        if (!facet.HasValue && facetWidthBlocks <= 0)
        {
            error = "facetWidthBlocks is required when no facet number is given.";
            return false;
        }

        if (!MapSource.TryResolve(facet, mapFilePath, null, null, facetWidthBlocks, 0, 0, false, out var source, out error))
            return false;

        try
        {
            int mapWidth = source.WidthBlocks * 8;
            int mapHeight = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, source.WidthBlocks) * 8;
            if (x > mapWidth - width || y > mapHeight - height)
            {
                error = string.Create(Invariant, $"Region is outside the map: valid X 0-{mapWidth - 1}, Y 0-{mapHeight - 1}.");
                return false;
            }

            // One extra row and column for the far corners, clipped at the map edge.
            int readWidth = Math.Min(width + 1, mapWidth - x);
            int readHeight = Math.Min(height + 1, mapHeight - y);
            var cells = MapCoordinateReader.GetRegion(source.MapFile, source.StaticsFile, source.StaIdxFile, source.WidthBlocks, x, y, readWidth, readHeight, includeStatics: false);
            region = new CornerRegion(cells, readWidth, readHeight, width, height, source.MapFile);
            return true;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            error = $"Failed to read the map: {ex.Message}";
            return false;
        }
    }

    /// <summary>The tiles read for a region. A corner outside the map counts as the tile itself.</summary>
    private sealed record CornerRegion(
        List<MapCoordinateInfo> Cells,
        int ReadWidth,
        int ReadHeight,
        int Width,
        int Height,
        string MapFile)
    {
        public IEnumerable<(MapCoordinateInfo Tile, MapCoordinateInfo Right, MapCoordinateInfo Left, MapCoordinateInfo Bottom)> Tiles()
        {
            for (int dy = 0; dy < Height; dy++)
            {
                for (int dx = 0; dx < Width; dx++)
                {
                    var tile = At(dx, dy);
                    bool hasRight = dx + 1 < ReadWidth;
                    bool hasLeft = dy + 1 < ReadHeight;
                    yield return (
                        tile,
                        hasRight ? At(dx + 1, dy) : tile,
                        hasLeft ? At(dx, dy + 1) : tile,
                        hasRight && hasLeft ? At(dx + 1, dy + 1) : tile);
                }
            }
        }

        private MapCoordinateInfo At(int dx, int dy) => Cells[dy * ReadWidth + dx];
    }
}
