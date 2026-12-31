using System.Buffers.Binary;

namespace UltimaAware.Services;

/// <summary>
/// Decodes gumps (interface art). The data starts with one int32 per row giving where that
/// row's runs begin, counted in 4-byte words from the start of the data. Each run is a 16-bit
/// color and a 16-bit length; color 0 is transparent. The UOP form puts int32 width and height
/// in front; the classic form keeps them in the idx "extra" field.
/// </summary>
internal static class GumpReader
{
    private const int MaxSide = 4096;
    private const int HeaderSize = 8;

    /// <summary>Decodes one gump from gumpartLegacyMUL.uop, or null if it has no entry.</summary>
    public static ArtImage? GetGump(string gumpArtUopFilePath, int gumpId)
    {
        var entries = UopFileReader.ReadEntries(gumpArtUopFilePath);
        var hash = UopHashHelper.HashFileName(UopHashHelper.GumpFileName(gumpId));
        var entry = UopFileReader.FindEntryByHash(entries, hash);
        if (entry is null)
            return null;

        var data = UopFileReader.ReadEntryData(gumpArtUopFilePath, entry);
        if (data.Length < HeaderSize)
            throw new InvalidDataException("Gump data too short to contain a header.");

        int width = BinaryPrimitives.ReadInt32LittleEndian(data);
        int height = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        return Decode(data.AsSpan(HeaderSize), width, height);
    }

    /// <summary>Decodes one gump from gumpart.mul and gumpidx.mul, or null if it has no entry.</summary>
    public static ArtImage? GetGumpMul(string gumpIdxFilePath, string gumpMulFilePath, int gumpId)
    {
        var entry = MulIdxReader.ReadEntryAt(gumpIdxFilePath, gumpId);
        if (entry is null)
            return null;

        var data = MulIdxReader.ReadEntryData(gumpMulFilePath, entry);
        return Decode(data, (entry.Extra >> 16) & 0xFFFF, entry.Extra & 0xFFFF);
    }

    private static ArtImage Decode(ReadOnlySpan<byte> data, int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide)
            throw new InvalidDataException($"Implausible gump dimensions ({width}x{height}); refusing to render potentially garbage data.");

        if (height * 4 > data.Length)
            throw new InvalidDataException("Gump lookup table extends past end of data.");

        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            long position = BinaryPrimitives.ReadInt32LittleEndian(data[(y * 4)..]) * 4L;
            if (position < 0)
                throw new InvalidDataException("Gump row offset is negative.");

            // position only moves forward, so this ends at the end of the data at the latest.
            int x = 0;
            while (x < width && position + 4 <= data.Length)
            {
                var run = data[(int)position..];
                ushort color = BinaryPrimitives.ReadUInt16LittleEndian(run);
                int end = Math.Min(x + BinaryPrimitives.ReadUInt16LittleEndian(run[2..]), width);
                position += 4;

                if (color == 0)
                    x = end;

                for (; x < end; x++)
                    Rgb555.WriteOpaque(rgba, y * width + x, color);
            }
        }

        return new ArtImage(width, height, rgba);
    }
}
