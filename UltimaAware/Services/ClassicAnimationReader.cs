namespace UltimaAware.Services;

/// <summary>
/// Decodes body animations from the classic anim.mul to anim6.mul pairs. Each index record holds
/// one direction of one action: a 256-color palette, a frame table and the frames.
/// </summary>
internal static class ClassicAnimationReader
{
    private const int PaletteSize = 256;
    private const int MaxFrames = 512;

    /// <summary>The name of animation file 1 to 6 with the given extension (idx or mul).</summary>
    public static string FileName(int fileType, string extension) =>
        fileType == 1 ? $"anim.{extension}" : $"anim{(char)('0' + fileType)}.{extension}";

    /// <summary>The first index record of a body's block, and how many actions the block holds.</summary>
    public static (long FirstRecord, int ActionCount) BodyBlock(int fileType, int body)
    {
        // Low, middle and high body ranges hold 110, 65 or 175 records (5 per action).
        if (fileType == 3)
        {
            return body < 300 ? (body * 65L, 13)
                : body < 400 ? (33000 + ((body - 300L) * 110), 22)
                : (35000 + ((body - 400L) * 175), 35);
        }

        // The client treats body 34 in anim5 as a middle range body.
        bool low = body < 200 && !(fileType == 5 && body == 34);
        return low ? (body * 110L, 22)
            : body < 400 ? (22000 + ((body - 200L) * 65), 13)
            : (35000 + ((body - 400L) * 175), 35);
    }

    /// <summary>
    /// Every frame of one body, action and direction, using bodyconv.def to pick the file.
    /// Null if there is no such record; a null item is an empty frame.
    /// </summary>
    public static List<AnimationFrameImage?>? GetFrames(string uoDirectoryPath, int body, int action, int direction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(action);
        ArgumentOutOfRangeException.ThrowIfNegative(direction);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(direction, 7);

        var (fileType, resolvedBody) = BodyConverterReader.Resolve(Path.Combine(uoDirectoryPath, "bodyconv.def"), body);

        var idxName = FileName(fileType, "idx");
        var mulName = FileName(fileType, "mul");
        var idxPath = Path.Combine(uoDirectoryPath, idxName);
        var mulPath = Path.Combine(uoDirectoryPath, mulName);
        if (!File.Exists(idxPath) || !File.Exists(mulPath))
            throw new FileNotFoundException($"Could not find {idxName} and {mulName} under {uoDirectoryPath}.");

        var (firstRecord, actionCount) = BodyBlock(fileType, resolvedBody);
        long record = firstRecord + (action * (long)AnimationReader.StoredDirections) + AnimationReader.StoredDirection(direction);
        if (action >= actionCount || record > int.MaxValue)
            return null;

        var entry = MulIdxReader.ReadEntryAt(idxPath, (int)record);
        return entry is null ? null : ParseFrames(MulIdxReader.ReadEntryData(mulPath, entry), direction > 4);
    }

    private static List<AnimationFrameImage?> ParseFrames(byte[] data, bool flip)
    {
        if (data.Length < (PaletteSize * 2) + 4)
            throw new InvalidDataException("The animation record is too short for a palette and frame table.");

        using var reader = new BinaryReader(new MemoryStream(data));

        var palette = new ushort[PaletteSize];
        for (int i = 0; i < PaletteSize; i++)
        {
            ushort raw = reader.ReadUInt16();
            palette[i] = raw == 0 ? (ushort)0 : (ushort)(raw ^ 0x8000);
        }

        long tableStart = reader.BaseStream.Position;
        int frameCount = reader.ReadInt32();
        if (frameCount <= 0 || frameCount > MaxFrames)
            throw new InvalidDataException($"Implausible animation frame count ({(uint)frameCount}).");

        var offsets = new long[frameCount];
        for (int i = 0; i < frameCount; i++)
            offsets[i] = tableStart + reader.ReadInt32();

        var frames = new List<AnimationFrameImage?>(frameCount);
        long pixelsLeft = AnimationReader.MaxDecodedPixels;

        foreach (long offset in offsets)
        {
            if (offset < 0 || offset >= data.Length)
            {
                frames.Add(null);
                continue;
            }

            reader.BaseStream.Position = offset;
            frames.Add(AnimationReader.DecodeFrame(reader, palette, flip, ref pixelsLeft));
        }

        return frames;
    }
}
