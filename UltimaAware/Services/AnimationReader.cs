using System.Globalization;

namespace UltimaAware.Services;

/// <summary>One decoded animation frame: RGBA pixels and the draw anchor.</summary>
internal sealed record AnimationFrameImage(int Width, int Height, byte[] Rgba, int CenterX, int CenterY);

/// <summary>
/// Decodes body animations from the AnimationFrame*.uop archives: one entry per body and action,
/// holding a frame table, then a 256-color palette and run-length pixel data for each frame.
/// </summary>
internal static class AnimationReader
{
    public const int MaxActions = 80;
    public const int StoredDirections = 5;
    public const int MaxFrameSlots = 2_560;
    public const long MaxDecodedPixels = 16_777_216;

    private const int MaxSide = 4096;
    private const int PaletteSize = 256;
    private const int HeaderLength = 40;
    private const int FrameCountOffset = 32;
    private const uint FrameTerminator = 0x7FFF7FFF;
    private const uint OffsetSignFlip = (0x200u << 22) | (0x200u << 12);

    public static string VirtualPath(int body, int action) =>
        string.Create(CultureInfo.InvariantCulture, $"build/animationlegacyframe/{body:D6}/{action:D2}.bin");

    /// <summary>Directions 0 to 4 are stored; 5, 6 and 7 are mirrored copies of 3, 2 and 1.</summary>
    public static int StoredDirection(int direction) =>
        direction < StoredDirections ? direction : direction - ((direction - 4) * 2);

    /// <summary>
    /// Every frame of one body, action and direction, from the first archive that holds it.
    /// Null if no archive does; a null item is an empty frame.
    /// </summary>
    public static List<AnimationFrameImage?>? GetFrames(IReadOnlyList<string> uopFilePaths, int body, int action, int direction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(action);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(action, MaxActions);
        ArgumentOutOfRangeException.ThrowIfNegative(direction);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(direction, 7);

        ulong hash = UopHashHelper.HashFileName(VirtualPath(body, action));
        foreach (var path in uopFilePaths)
        {
            if (!File.Exists(path))
                continue;

            var entry = UopFileReader.FindEntryByHash(UopFileReader.ReadEntries(path), hash);
            if (entry is not null)
                return ParseFrames(UopFileReader.ReadEntryData(path, entry), StoredDirection(direction), direction > 4);
        }

        return null;
    }

    /// <summary>
    /// Decodes one frame (center, size, then pixel runs), which both animation formats share.
    /// Returns null for an empty or implausible size. Takes the pixels from the remaining budget.
    /// </summary>
    public static AnimationFrameImage? DecodeFrame(BinaryReader reader, ushort[] palette, bool flip, ref long pixelsLeft)
    {
        int centerX = reader.ReadInt16();
        int centerY = reader.ReadInt16();
        int width = reader.ReadUInt16();
        int height = reader.ReadUInt16();

        if (width == 0 || height == 0 || width > MaxSide || height > MaxSide)
            return null;

        pixelsLeft -= (long)width * height;
        if (pixelsLeft < 0)
            throw new InvalidDataException("The animation is over the limit of 16,777,216 decoded pixels.");

        // Run offsets assume rows padded to an even number of pixels.
        int stride = width + (width % 2);
        int xBase = centerX - 0x200;
        int yBase = centerY + height - 0x200;
        long basePixel = (flip ? width - 1 - xBase : xBase) + ((long)yBase * stride);
        int step = flip ? -1 : 1;
        var rgba = new byte[width * height * 4];

        // Every pass reads at least 4 bytes, so damaged data ends with EndOfStreamException.
        for (uint header = reader.ReadUInt32(); header != FrameTerminator; header = reader.ReadUInt32())
        {
            uint run = header ^ OffsetSignFlip;
            int row = (int)((run >> 12) & 0x3FF);
            int column = (int)((run >> 22) & 0x3FF);
            int length = (int)(run & 0xFFF);
            long start = basePixel + ((long)row * stride) + (step * column);

            for (int k = 0; k < length; k++)
                Plot(rgba, width, height, stride, start + (step * k), palette[reader.ReadByte()]);
        }

        return new AnimationFrameImage(width, height, rgba, flip ? width - centerX : centerX, centerY);
    }

    // Color 0 is transparent; pixels outside the frame are dropped.
    private static void Plot(byte[] rgba, int width, int height, int stride, long pixel, ushort color)
    {
        if (color == 0 || pixel < 0)
            return;

        long y = pixel / stride;
        long x = pixel % stride;
        if (x < width && y < height)
            Rgb555.WriteOpaque(rgba, (int)((y * width) + x), color);
    }

    private static List<AnimationFrameImage?> ParseFrames(byte[] data, int direction, bool flip)
    {
        if (data.Length < HeaderLength)
            throw new InvalidDataException("The animation data is too short for its header.");

        using var reader = new BinaryReader(new MemoryStream(data));
        var stream = reader.BaseStream;

        stream.Position = FrameCountOffset;
        int frameCount = reader.ReadInt32();
        uint tableStart = reader.ReadUInt32();
        if (frameCount <= 0 || frameCount > MaxFrameSlots || tableStart >= data.Length)
            throw new InvalidDataException("The animation frame table header is not plausible.");

        stream.Position = tableStart;
        var slots = ReadFrameTable(reader, frameCount);

        int framesPerDirection = (int)Math.Round(slots.Count / (float)StoredDirections);
        if (framesPerDirection <= 0)
            throw new InvalidDataException("The animation frame table holds no usable frames.");

        var frames = new List<AnimationFrameImage?>();
        long pixelsLeft = MaxDecodedPixels;

        foreach (var (position, frameId, pixelOffset) in slots)
        {
            int frameDirection = (frameId - 1) / framesPerDirection;
            if (frameDirection < direction)
                continue;
            if (frameDirection > direction)
                break;

            if (position == 0)
            {
                frames.Add(null);
                continue;
            }

            long start = position + pixelOffset;
            if (start > data.Length - (PaletteSize * 2))
                throw new InvalidDataException("An animation frame points past the end of its data.");

            stream.Position = start;
            var palette = new ushort[PaletteSize];
            for (int i = 0; i < PaletteSize; i++)
                palette[i] = reader.ReadUInt16();

            frames.Add(DecodeFrame(reader, palette, flip, ref pixelsLeft));
        }

        return frames;
    }

    // Missing frame numbers become empty slots, so the direction math lines up.
    private static List<(long Position, int FrameId, uint PixelOffset)> ReadFrameTable(BinaryReader reader, int frameCount)
    {
        var slots = new List<(long Position, int FrameId, uint PixelOffset)>(frameCount);
        int lastId = 1;

        for (int i = 0; i < frameCount; i++)
        {
            long position = reader.BaseStream.Position;
            reader.ReadUInt16(); // group, unused
            int frameId = reader.ReadUInt16();
            reader.ReadInt64(); // unknown
            uint pixelOffset = reader.ReadUInt32();

            int gap = Math.Max(frameId - lastId - 1, 0);
            if (slots.Count + gap >= MaxFrameSlots)
                throw new InvalidDataException("The animation is over the limit of 2,560 frame slots.");

            for (int missing = 1; missing <= gap; missing++)
                slots.Add((0, lastId + missing, 0));

            slots.Add((position, frameId, pixelOffset));
            lastId = frameId;
        }

        return slots;
    }
}
