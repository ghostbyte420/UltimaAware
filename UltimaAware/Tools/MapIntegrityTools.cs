using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Whole-facet structural check of the map, statics index and statics files. Read-only.</summary>
[McpServerToolType]
internal static class MapIntegrityTools
{
    private const int MaxListed = 20;
    private const int IndexEntrySize = 12;
    private const int StaticRecordSize = 7;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Checks a facet's map, staidx and statics files for structural problems: block count vs size, staidx entry count, index entries pointing past the end of the statics file, and record lengths not a multiple of 7. Read-only.")]
    public static string CheckMapIntegrity(
        [Description("Facet number (0-5 defaults, higher = custom map).")] int? facet = null,
        [Description("Full path to the map file. Not needed when facet is given.")] string? mapUopFilePath = null,
        [Description("Full path to staticsN.mul. Not needed when facet is given.")] string? staticsMulFilePath = null,
        [Description("Full path to staidxN.mul. Not needed when facet is given.")] string? staIdxMulFilePath = null,
        [Description("Facet width in 8x8 blocks, 1 to 1250.")] int facetWidthBlocks = 0,
        [Description("Facet width in tiles (divisible by 8).")] int facetWidthTiles = 0,
        [Description("Facet height in tiles (divisible by 8).")] int facetHeightTiles = 0)
    {
        if (!MapSource.TryResolve(facet, mapUopFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, facetWidthTiles, facetHeightTiles, true, out var source, out var error))
            return error;

        try
        {
            int widthBlocks = source.WidthBlocks;
            long blocks = MapCoordinateReader.CountBlocks(source.MapFile);
            int heightBlocks = MapCoordinateReader.ResolveHeightBlocks(source.MapFile, widthBlocks);

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Map: {widthBlocks * 8} x {heightBlocks * 8} tiles, {widthBlocks} x {heightBlocks} blocks, file holds {blocks} blocks (expected {(long)widthBlocks * heightBlocks}).");

            long indexLength = new FileInfo(source.StaIdxFile).Length;
            long staticsLength = new FileInfo(source.StaticsFile).Length;
            long entries = indexLength / IndexEntrySize;
            long problems = 0;
            if (indexLength % IndexEntrySize != 0)
            {
                problems++;
                sb.AppendLine(Invariant, $"PROBLEM: staidx size {indexLength} is not a multiple of {IndexEntrySize}.");
            }

            if (entries != blocks)
            {
                problems++;
                sb.AppendLine(Invariant, $"PROBLEM: staidx has {entries} entries but the map has {blocks} blocks.");
            }

            long withStatics = 0, totalRecords = 0, badEntries = 0;
            using var reader = new BinaryReader(new BufferedStream(File.OpenRead(source.StaIdxFile), 1 << 16));
            for (long i = 0; i < entries; i++)
            {
                int offset = reader.ReadInt32();
                int length = reader.ReadInt32();
                reader.ReadInt32();
                if (offset < 0 || length <= 0)
                    continue;

                withStatics++;
                string? why = null;
                if (length % StaticRecordSize != 0)
                    why = string.Create(Invariant, $"length {length} not a multiple of {StaticRecordSize}");
                else if ((long)offset + length > staticsLength)
                    why = string.Create(Invariant, $"offset {offset} + length {length} past end of statics ({staticsLength})");

                if (why is null)
                {
                    totalRecords += length / StaticRecordSize;
                    continue;
                }

                badEntries++;
                if (badEntries <= MaxListed)
                    sb.AppendLine(Invariant, $"PROBLEM: block {i} (blockX {i / heightBlocks}, blockY {i % heightBlocks}): {why}");
            }

            problems += badEntries;
            sb.AppendLine(Invariant, $"Statics: {withStatics} blocks have statics, {totalRecords} valid records, {badEntries} bad index entries.");
            if (badEntries > MaxListed)
                sb.AppendLine(Invariant, $"  ... {badEntries - MaxListed} more bad entries not listed");

            sb.AppendLine(problems == 0 ? "RESULT: no structural problems found." : string.Create(Invariant, $"RESULT: {problems} problem(s) found."));
            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to check map integrity: {ex.Message}";
        }
    }
}
