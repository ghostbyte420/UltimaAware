namespace UltimaAware.Services;

/// <summary>One tile of a multi, placed relative to the multi's center.</summary>
internal sealed record MultiComponent(int ItemId, int X, int Y, int Z, bool Visible);

/// <summary>A decoded multi (house, boat and so on).</summary>
internal sealed record MultiDetail(int MultiId, List<MultiComponent> Components);

/// <summary>
/// Reads multi.idx and multi.mul. A record is item id (uint16), x, y, z (int16) and flags
/// (uint32); newer clients add 4 more bytes, for 16 instead of 12.
/// </summary>
internal static class MultiReader
{
    private const int OldRecordSize = 12;
    private const int NewRecordSize = 16;
    private const int MaxEntrySize = 1024 * 1024;

    /// <summary>Returns the multi, or null if the id is unused.</summary>
    public static MultiDetail? GetMulti(string multiIdxFilePath, string multiMulFilePath, int multiId)
    {
        var entries = MulIdxReader.ReadIndex(multiIdxFilePath);
        var entry = entries.Find(e => e.Index == multiId);
        if (entry is null)
            return null;

        if (entry.Length > MaxEntrySize)
            throw new InvalidDataException($"Multi {multiId} is larger than 1 MB.");

        // One entry cannot tell the sizes apart when its length divides by both (48, 96, ...),
        // so the whole index decides: any length that is not a multiple of 16 means the old size.
        int recordSize = entries.TrueForAll(e => e.Length % NewRecordSize == 0) ? NewRecordSize : OldRecordSize;

        var data = MulIdxReader.ReadEntryData(multiMulFilePath, entry);
        int count = data.Length / recordSize;
        var components = new List<MultiComponent>(count);

        for (int i = 0; i < count; i++)
        {
            var record = data.AsSpan(i * recordSize, recordSize);
            components.Add(new MultiComponent(
                BitConverter.ToUInt16(record),
                BitConverter.ToInt16(record[2..]),
                BitConverter.ToInt16(record[4..]),
                BitConverter.ToInt16(record[6..]),
                BitConverter.ToUInt32(record[8..]) != 0));
        }

        return new MultiDetail(multiId, components);
    }
}
