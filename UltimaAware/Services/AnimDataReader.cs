namespace UltimaAware.Services;

/// <summary>Frame offsets and timing for one animated item tile.</summary>
internal sealed record AnimDataEntry(sbyte[] FrameData, byte Unknown, byte FrameCount, byte FrameInterval, byte FrameStart);

/// <summary>
/// Reads animdata.mul: chunks of a 4-byte header and 8 entries, addressed by ID with no index file.
/// </summary>
internal static class AnimDataReader
{
    public const int OffsetCount = 64;

    private const int ChunkHeaderSize = 4;
    private const int EntrySize = OffsetCount + 4;
    private const int EntriesPerChunk = 8;
    private const int ChunkSize = ChunkHeaderSize + (EntrySize * EntriesPerChunk);

    /// <summary>One entry by ID; null if past the end of the file or without frames.</summary>
    public static AnimDataEntry? GetAnimData(string animDataMulFilePath, int id)
    {
        if (id < 0)
            return null;

        long offset = ((long)(id / EntriesPerChunk) * ChunkSize)
            + ChunkHeaderSize
            + ((id % EntriesPerChunk) * EntrySize);

        using var stream = File.OpenRead(animDataMulFilePath);
        if (offset + EntrySize > stream.Length)
            return null;

        var record = new byte[EntrySize];
        stream.Position = offset;
        stream.ReadExactly(record);

        // After the offsets: unknown, frame count, interval, start.
        byte frameCount = record[OffsetCount + 1];
        if (frameCount == 0)
            return null;

        var frameData = new sbyte[OffsetCount];
        for (int i = 0; i < OffsetCount; i++)
            frameData[i] = unchecked((sbyte)record[i]);

        return new AnimDataEntry(frameData, record[OffsetCount], frameCount, record[OffsetCount + 2], record[OffsetCount + 3]);
    }
}
