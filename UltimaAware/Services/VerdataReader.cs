namespace UltimaAware.Services;

/// <summary>One verdata.mul patch: which client file and record it replaces, and where the data is.</summary>
internal sealed record VerdataPatch(int Index, int FileId, int FileIndex, int Lookup, int Length, int Extra);

/// <summary>The number of patches in the file and the ones that were asked for.</summary>
internal sealed record VerdataPage(int Total, List<VerdataPatch> Patches);

/// <summary>
/// Reads verdata.mul: a 4-byte count, then 20-byte records of file id, index, lookup,
/// length and extra.
/// </summary>
internal static class VerdataReader
{
    private const int CountSize = 4;
    private const int RecordSize = 20;
    private const int MaxPatches = 5_000_000;

    private static readonly Dictionary<int, string> FileNames = new()
    {
        [0] = "map0.mul",
        [1] = "staidx0.mul",
        [2] = "statics0.mul",
        [3] = "artidx.mul",
        [4] = "art.mul",
        [5] = "anim.idx",
        [6] = "anim.mul",
        [7] = "soundidx.mul",
        [8] = "sound.mul",
        [9] = "texidx.mul",
        [10] = "texmaps.mul",
        [11] = "gumpidx.mul",
        [12] = "gumpart.mul",
        [13] = "multi.idx",
        [14] = "multi.mul",
        [15] = "skills.idx",
        [16] = "skills.mul",
        [30] = "tiledata.mul",
        [31] = "animdata.mul"
    };

    public static string GetFileName(int fileId) => FileNames.GetValueOrDefault(fileId) ?? $"file{fileId}";

    /// <summary>Reads up to limit patches starting at offset; only those records are read.</summary>
    public static VerdataPage ReadPage(string verdataMulFilePath, int offset, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        using var stream = File.OpenRead(verdataMulFilePath);
        if (stream.Length < CountSize)
            throw new InvalidDataException("verdata.mul is shorter than its 4-byte count.");

        using var reader = new BinaryReader(stream);
        int count = reader.ReadInt32();
        if (count < 0 || count > MaxPatches)
            throw new InvalidDataException($"verdata.mul claims {count} patches; refusing to read it.");

        // A cut off file holds fewer records than it claims.
        int total = (int)Math.Min(count, (stream.Length - CountSize) / RecordSize);
        var patches = new List<VerdataPatch>();
        stream.Seek(CountSize + (long)Math.Min(offset, total) * RecordSize, SeekOrigin.Begin);

        for (int i = offset; i < total && patches.Count < limit; i++)
        {
            patches.Add(new VerdataPatch(
                i,
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32()));
        }

        return new VerdataPage(total, patches);
    }
}
