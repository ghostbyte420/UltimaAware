using System.Text;

namespace UltimaAware.Services;

/// <summary>
/// Draws a downsampled ASCII terrain picture from a map file (UOP or flat mapN.mul),
/// using the average altitude of each 8x8 block.
/// </summary>
internal static class MapAsciiRenderer
{
    // 4 header bytes + 64 tiles of (2-byte land ID + 1-byte Z).
    private const int BlockSize = 4 + 64 * 3;
    private const int TilesPerBlock = 64;
    private const uint UopMagic = 0x0050594D;

    public static string Render(
        string mapFilePath,
        int outputWidth,
        int outputHeight,
        int facetWidthBlocks,
        int facetHeightBlocks)
    {
        // Column-major, null where the file has no block.
        var blockZ = new sbyte?[facetWidthBlocks * facetHeightBlocks];
        int skipped = 0;

        if (IsUop(mapFilePath))
            skipped = ReadUopBlocks(mapFilePath, blockZ);
        else
            ReadFlatBlocks(mapFilePath, blockZ);

        var picture = Draw(blockZ, outputWidth, outputHeight, facetWidthBlocks, facetHeightBlocks);
        return skipped == 0 ? picture : $"{picture}({skipped} unreadable UOP entries skipped)\n";
    }

    private static bool IsUop(string mapFilePath)
    {
        using var stream = File.OpenRead(mapFilePath);
        using var reader = new BinaryReader(stream);
        return stream.Length >= 4 && reader.ReadUInt32() == UopMagic;
    }

    private static int ReadUopBlocks(string mapFilePath, sbyte?[] blockZ)
    {
        int skipped = 0;
        int blockIndex = 0;

        foreach (var entry in UopFileReader.ReadEntries(mapFilePath).OrderBy(e => e.Offset))
        {
            if (blockIndex >= blockZ.Length)
                break;

            byte[] data;
            try
            {
                data = UopFileReader.ReadEntryData(mapFilePath, entry);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                skipped++;
                continue;
            }

            for (int b = 0; b < data.Length / BlockSize && blockIndex < blockZ.Length; b++, blockIndex++)
                blockZ[blockIndex] = AverageZ(data.AsSpan(b * BlockSize, BlockSize));
        }

        return skipped;
    }

    private static void ReadFlatBlocks(string mapFilePath, sbyte?[] blockZ)
    {
        using var stream = File.OpenRead(mapFilePath);
        var block = new byte[BlockSize];

        for (int i = 0; i < blockZ.Length && stream.Position + BlockSize <= stream.Length; i++)
        {
            stream.ReadExactly(block);
            blockZ[i] = AverageZ(block);
        }
    }

    private static sbyte AverageZ(ReadOnlySpan<byte> block)
    {
        int sum = 0;
        for (int t = 0; t < TilesPerBlock; t++)
            sum += (sbyte)block[4 + t * 3 + 2];

        return (sbyte)(sum / TilesPerBlock);
    }

    private static string Draw(
        sbyte?[] blockZ,
        int outputWidth,
        int outputHeight,
        int facetWidthBlocks,
        int facetHeightBlocks)
    {
        var sb = new StringBuilder();
        double blocksPerCellX = (double)facetWidthBlocks / outputWidth;
        double blocksPerCellY = (double)facetHeightBlocks / outputHeight;

        for (int cy = 0; cy < outputHeight; cy++)
        {
            int by0 = (int)(cy * blocksPerCellY);
            int by1 = Math.Min(facetHeightBlocks, Math.Max(by0 + 1, (int)((cy + 1) * blocksPerCellY)));

            for (int cx = 0; cx < outputWidth; cx++)
            {
                int bx0 = (int)(cx * blocksPerCellX);
                int bx1 = Math.Min(facetWidthBlocks, Math.Max(bx0 + 1, (int)((cx + 1) * blocksPerCellX)));

                int sum = 0;
                int count = 0;
                for (int bx = bx0; bx < bx1; bx++)
                {
                    for (int by = by0; by < by1; by++)
                    {
                        if (blockZ[bx * facetHeightBlocks + by] is sbyte z)
                        {
                            sum += z;
                            count++;
                        }
                    }
                }

                sb.Append(count == 0 ? ' ' : ToChar(sum / (double)count));
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static char ToChar(double z) => z switch
    {
        <= -20 => '~', // deep water
        <= -2 => '.',  // shallow water / low ground
        <= 15 => ':',  // plains
        <= 35 => '+',  // hills
        <= 60 => '*',  // mountains
        _ => '^',      // peaks
    };
}
