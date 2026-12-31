namespace UltimaAware.Services;

/// <summary>
/// Reads light.mul and lightidx.mul: one signed intensity per pixel, shown as a grayscale image.
/// </summary>
internal static class LightReader
{
    public const int MaxSide = 4096;

    private const int IndexRecordSize = 12;
    private const int FullLevel = 0x1F;

    /// <summary>Decodes one light; null if unused or without a size.</summary>
    public static ArtImage? GetLight(string lightIdxFilePath, string lightMulFilePath, int lightId)
    {
        var entry = MulIdxReader.ReadEntryAt(lightIdxFilePath, lightId);
        if (entry is null)
            return null;

        // The index "extra" field packs the size: width low, height high.
        int width = entry.Extra & 0xFFFF;
        int height = (entry.Extra >> 16) & 0xFFFF;
        if (width == 0 || height == 0)
            return null;

        if (width > MaxSide || height > MaxSide)
            throw new InvalidDataException($"Light entry has an implausible size ({(uint)width}x{(uint)height}).");

        var data = MulIdxReader.ReadEntryData(lightMulFilePath, entry);
        var rgba = new byte[width * height * 4];

        int pixelCount = Math.Min(data.Length, width * height);
        for (int i = 0; i < pixelCount; i++)
        {
            int level = Math.Clamp(FullLevel + unchecked((sbyte)data[i]), 0, FullLevel);
            byte gray = (byte)(level * 255 / FullLevel);

            int offset = i * 4;
            (rgba[offset], rgba[offset + 1], rgba[offset + 2], rgba[offset + 3]) = (gray, gray, gray, 255);
        }

        return new ArtImage(width, height, rgba);
    }

    /// <summary>Number of index records, including unused ones.</summary>
    public static long GetCount(string lightIdxFilePath) =>
        new FileInfo(lightIdxFilePath).Length / IndexRecordSize;
}
