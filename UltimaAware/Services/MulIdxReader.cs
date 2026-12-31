namespace UltimaAware.Services;

/// <summary>One .idx record: where a piece of data sits in the matching .mul file.</summary>
internal sealed record MulEntry(int Index, int Offset, int Length, int Extra);

/// <summary>
/// Reads classic UO .idx + .mul file pairs (art, gumpart, sound and others).
/// </summary>
internal static class MulIdxReader
{
    // offset (4 bytes), length (4 bytes), extra (4 bytes)
    private const int RecordSize = 12;

    /// <summary>Reads every used entry from an .idx file.</summary>
    public static List<MulEntry> ReadIndex(string idxFilePath)
    {
        var entries = new List<MulEntry>();
        using var stream = File.OpenRead(idxFilePath);
        using var reader = new BinaryReader(stream);

        for (int index = 0; stream.Position + RecordSize <= stream.Length; index++)
        {
            int offset = reader.ReadInt32();
            int length = reader.ReadInt32();
            int extra = reader.ReadInt32();

            // Offset -1 marks an unused entry.
            if (offset >= 0 && length > 0)
                entries.Add(new MulEntry(index, offset, length, extra));
        }

        return entries;
    }

    /// <summary>Reads one record by position; null if out of range or unused.</summary>
    public static MulEntry? ReadEntryAt(string idxFilePath, int index)
    {
        if (index < 0)
            return null;

        long byteOffset = (long)index * RecordSize;
        using var stream = File.OpenRead(idxFilePath);
        if (byteOffset + RecordSize > stream.Length)
            return null;

        using var reader = new BinaryReader(stream);
        stream.Seek(byteOffset, SeekOrigin.Begin);

        int offset = reader.ReadInt32();
        int length = reader.ReadInt32();
        int extra = reader.ReadInt32();

        return offset >= 0 && length > 0 ? new MulEntry(index, offset, length, extra) : null;
    }

    /// <summary>Reads the raw bytes of one entry from the .mul file.</summary>
    public static byte[] ReadEntryData(string mulFilePath, MulEntry entry)
    {
        using var stream = File.OpenRead(mulFilePath);

        // Checked before allocating so a corrupt index cannot request a huge buffer.
        if (entry.Offset < 0 || entry.Length < 0 || (long)entry.Offset + entry.Length > stream.Length)
            throw new InvalidDataException($"Entry {entry.Index} points past the end of {mulFilePath}.");

        stream.Seek(entry.Offset, SeekOrigin.Begin);
        var buffer = new byte[entry.Length];
        stream.ReadExactly(buffer);
        return buffer;
    }
}
