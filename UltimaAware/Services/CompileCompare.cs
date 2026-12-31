using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace UltimaAware.Services;

/// <summary>
/// Compares the files two compile runs produced (a "before" folder and an "after" folder).
/// It does not run the compiler. For map files (map0.mul ...) it also counts which blocks and tiles changed.
/// Read-only.
/// </summary>
internal static class CompileCompare
{
    public const int MaxFiles = 5000;

    private const int BlockBytes = 196;
    private const int HeaderBytes = 4;
    private const int CellsPerBlock = 64;
    private const int CellBytes = 3;
    private const int BlockSide = 8;
    private const int MaxFileLines = 200;
    private const int MaxResultsLimit = 1000;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly Regex MapNameRx = SourceScan.NewRegex(
        @"^map\d+\.mul$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Run(string beforeFolder, string afterFolder, int maxResults, int facetHeightBlocks)
    {
        PathGuard.RequireFullyQualified(beforeFolder);
        PathGuard.RequireFullyQualified(afterFolder);
        if (!Directory.Exists(beforeFolder))
            return "FAILED: Before folder not found: " + beforeFolder;
        if (!Directory.Exists(afterFolder))
            return "FAILED: After folder not found: " + afterFolder;
        if (string.Equals(Path.GetFullPath(beforeFolder), Path.GetFullPath(afterFolder), StringComparison.OrdinalIgnoreCase))
            return "FAILED: Both folders are the same folder. Give two different compile outputs.";
        if (maxResults < 1 || maxResults > MaxResultsLimit)
            return "FAILED: maxResults must be from 1 to 1000.";
        if (facetHeightBlocks < 0)
            return "FAILED: facetHeightBlocks cannot be negative. Use 0 if you do not know it.";
        return SourceScan.Guarded(() => Build(beforeFolder, afterFolder, maxResults, facetHeightBlocks));
    }

    private static string Build(string beforeFolder, string afterFolder, int maxResults, int facetHeightBlocks)
    {
        var before = ListFiles(beforeFolder);
        var after = ListFiles(afterFolder);
        var names = before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("# Compile output comparison");
        sb.AppendLine("Before: " + beforeFolder);
        sb.AppendLine("After:  " + afterFolder);
        sb.AppendLine("Nothing was changed. This only reads and compares.");
        sb.AppendLine();

        int same = 0, different = 0, onlyOne = 0, shown = 0;
        var mapNotes = new StringBuilder();
        foreach (var name in names)
        {
            bool inBefore = before.TryGetValue(name, out var beforePath);
            bool inAfter = after.TryGetValue(name, out var afterPath);
            string line;
            if (!inBefore || !inAfter)
            {
                onlyOne++;
                line = $"- {name}: only in {(inBefore ? "BEFORE" : "AFTER")}";
            }
            else if (Hash(beforePath!) == Hash(afterPath!))
            {
                same++;
                line = $"- {name}: same";
            }
            else
            {
                different++;
                line = string.Create(Invariant,
                    $"- {name}: DIFFERENT (before {new FileInfo(beforePath!).Length} bytes, after {new FileInfo(afterPath!).Length} bytes)");
                if (MapNameRx.IsMatch(Path.GetFileName(name)))
                    AddMapDetail(mapNotes, name, beforePath!, afterPath!, maxResults, facetHeightBlocks);
            }
            if (shown++ < MaxFileLines)
                sb.AppendLine(line);
        }
        if (names.Count > MaxFileLines)
            sb.AppendLine(Invariant, $"(+{names.Count - MaxFileLines} more files not listed)");
        sb.AppendLine();
        sb.AppendLine(Invariant, $"Summary: {same} same, {different} different, {onlyOne} only in one folder.");
        if (mapNotes.Length > 0)
        {
            sb.AppendLine();
            sb.Append(mapNotes);
        }
        return sb.ToString();
    }

    private static Dictionary<string, string> ListFiles(string folder)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (map.Count == MaxFiles)
                throw new InvalidDataException($"{folder}: more than 5,000 files.");
            map[Path.GetRelativePath(folder, file)] = file;
        }
        return map;
    }

    private static string Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void AddMapDetail(StringBuilder sb, string name, string beforePath, string afterPath,
        int maxResults, int heightBlocks)
    {
        long blocksBefore = new FileInfo(beforePath).Length / BlockBytes;
        long blocksAfter = new FileInfo(afterPath).Length / BlockBytes;
        sb.AppendLine("## Map detail for " + name);
        sb.AppendLine(Invariant, $"Blocks before: {blocksBefore}. Blocks after: {blocksAfter}. A block is an 8 by 8 square of tiles.");
        if (blocksBefore != blocksAfter)
            sb.AppendLine("The two maps are not the same size. Only the blocks they share are compared.");

        using var before = new FileStream(beforePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var after = new FileStream(afterPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var a = new byte[BlockBytes];
        var b = new byte[BlockBytes];
        long block = 0, diffBlocks = 0, diffTiles = 0, diffZ = 0, listed = 0;
        var examples = new StringBuilder();
        while (before.ReadAtLeast(a, BlockBytes, throwOnEndOfStream: false) == BlockBytes
            && after.ReadAtLeast(b, BlockBytes, throwOnEndOfStream: false) == BlockBytes)
        {
            bool blockDiffers = false;
            for (int cell = 0; cell < CellsPerBlock; cell++)
            {
                int offset = HeaderBytes + cell * CellBytes;
                int tileA = a[offset] | (a[offset + 1] << 8);
                int tileB = b[offset] | (b[offset + 1] << 8);
                int zA = (sbyte)a[offset + 2];
                int zB = (sbyte)b[offset + 2];
                if (tileA == tileB && zA == zB)
                    continue;
                blockDiffers = true;
                if (tileA != tileB)
                    diffTiles++;
                if (zA != zB)
                    diffZ++;
                if (listed < maxResults)
                {
                    listed++;
                    examples.AppendLine(string.Create(Invariant,
                        $"- {Where(block, cell, heightBlocks)}: tile {tileA} -> {tileB}, height {zA} -> {zB}"));
                }
            }
            if (blockDiffers)
                diffBlocks++;
            block++;
        }
        sb.AppendLine(Invariant, $"Blocks that differ: {diffBlocks}");
        sb.AppendLine(Invariant, $"Tiles with a different land tile ID: {diffTiles}");
        sb.AppendLine(Invariant, $"Tiles with a different height (Z): {diffZ}");
        if (examples.Length > 0)
        {
            sb.AppendLine(heightBlocks > 0 ? "First changes (X, Y):" : "First changes (block number and cell). Give facetHeightBlocks to get X and Y:");
            sb.Append(examples);
        }
        sb.AppendLine();
    }

    // Map blocks are stored column by column: block = blockX * heightBlocks + blockY.
    private static string Where(long block, int cell, int heightBlocks)
    {
        if (heightBlocks <= 0)
            return string.Create(Invariant, $"block {block}, cell {cell}");
        long x = block / heightBlocks * BlockSide + cell % BlockSide;
        long y = block % heightBlocks * BlockSide + cell / BlockSide;
        return string.Create(Invariant, $"({x}, {y})");
    }
}
