using System.IO.Compression;

namespace UltimaAware.Services;

/// <summary>One entry inside a UOP archive; entries may be zlib-compressed.</summary>
internal sealed record UopEntry(
    int Index,
    long Offset,
    int HeaderLength,
    int CompressedLength,
    int DecompressedLength,
    ulong Hash,
    uint DataHash,
    short CompressionFlag);

/// <summary>
/// Reads UOP archives (map*LegacyMUL.uop, artLegacyMUL.uop). Entries live in a linked
/// chain of blocks and are listed in on-disk order.
/// </summary>
internal static class UopFileReader
{
    private const uint UopMagic = 0x0050594D; // "MYP\0"
    private const int HeaderSize = 28;
    private const int MaxInitialBuffer = 1 << 20;

    public static List<UopEntry> ReadEntries(string uopFilePath)
    {
        using var stream = File.OpenRead(uopFilePath);
        using var reader = new BinaryReader(stream);

        if (stream.Length < HeaderSize || reader.ReadUInt32() != UopMagic)
            throw new InvalidDataException($"Not a UOP file (bad header): {uopFilePath}");

        reader.ReadUInt32(); // version
        reader.ReadUInt32(); // signature
        long nextBlock = reader.ReadInt64();
        reader.ReadUInt32(); // block capacity
        reader.ReadUInt32(); // total file count

        var entries = new List<UopEntry>();
        var visitedBlocks = new HashSet<long>();

        while (nextBlock != 0)
        {
            // A repeated block offset would otherwise loop forever.
            if (nextBlock < 0 || nextBlock >= stream.Length || !visitedBlocks.Add(nextBlock))
                throw new InvalidDataException($"Corrupt UOP block chain at offset {nextBlock}: {uopFilePath}");

            stream.Seek(nextBlock, SeekOrigin.Begin);
            int filesInBlock = reader.ReadInt32();
            nextBlock = reader.ReadInt64();

            for (int i = 0; i < filesInBlock; i++)
            {
                long offset = reader.ReadInt64();
                int headerLength = reader.ReadInt32();
                int compressedLength = reader.ReadInt32();
                int decompressedLength = reader.ReadInt32();
                ulong hash = reader.ReadUInt64();
                uint dataHash = reader.ReadUInt32();
                short flag = reader.ReadInt16();

                if (offset != 0)
                    entries.Add(new UopEntry(entries.Count, offset, headerLength, compressedLength, decompressedLength, hash, dataHash, flag));
            }
        }

        return entries;
    }

    /// <summary>Finds the entry with the given filename hash, or null.</summary>
    public static UopEntry? FindEntryByHash(List<UopEntry> entries, ulong hash)
        => entries.Find(e => e.Hash == hash);

    /// <summary>Reads one entry's bytes, decompressing them if the entry is compressed.</summary>
    public static byte[] ReadEntryData(string uopFilePath, UopEntry entry)
    {
        using var stream = File.OpenRead(uopFilePath);

        if (entry.Offset < 0 || entry.HeaderLength < 0 || entry.CompressedLength < 0
            || entry.Offset > stream.Length - entry.HeaderLength - entry.CompressedLength)
            throw new InvalidDataException($"Entry {entry.Index} points past the end of {uopFilePath}.");

        stream.Seek(entry.Offset + entry.HeaderLength, SeekOrigin.Begin);
        var raw = new byte[entry.CompressedLength];
        stream.ReadExactly(raw);

        if (entry.CompressionFlag == 0)
            return raw;

        using var compressed = new MemoryStream(raw);
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        using var output = new MemoryStream(Math.Clamp(entry.DecompressedLength, 0, MaxInitialBuffer));
        zlib.CopyTo(output);
        return output.ToArray();
    }
}
