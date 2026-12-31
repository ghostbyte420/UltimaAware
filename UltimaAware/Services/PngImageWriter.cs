using System.Buffers.Binary;
using System.IO.Compression;

namespace UltimaAware.Services;

/// <summary>Writes 8-bit RGBA pixel buffers as PNG files, using only the .NET runtime.</summary>
internal static class PngImageWriter
{
    /// <summary>Largest image accepted: 10,002 x 10,002, a 10,000 tile map plus its 1 px border.</summary>
    public const long MaxPixels = 100_040_004;

    private const int BytesPerPixel = 4;
    private const byte BitDepth = 8;
    private const byte ColorTypeRgba = 6;

    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly byte[] NoFilter = [0];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Throws InvalidDataException for an image larger than the limit.</summary>
    public static void RequirePixelLimit(int width, int height)
    {
        if ((long)width * height > MaxPixels)
            throw new InvalidDataException($"Image {width}x{height} is over the limit of 100,040,004 pixels.");
    }

    /// <summary>Writes the buffer (4 bytes per pixel, row by row) to a PNG file, creating its folder.</summary>
    public static void SaveRgbaAsPng(byte[] rgba, int width, int height, string outputPngPath)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        RequirePixelLimit(width, height);

        if (rgba.Length != (long)width * height * BytesPerPixel)
            throw new ArgumentException("The pixel buffer does not match the width and height.", nameof(rgba));

        using var compressed = Compress(rgba, width, height);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = BitDepth;
        header[9] = ColorTypeRgba;

        var directory = Path.GetDirectoryName(outputPngPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var output = File.Create(outputPngPath);
        output.Write(Signature);
        WriteChunk(output, "IHDR"u8, header);
        WriteChunk(output, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, "IEND"u8, []);
    }

    /// <summary>IEEE CRC-32 as PNG uses it. Pass an earlier result to continue over more bytes.</summary>
    public static uint Crc32(ReadOnlySpan<byte> data, uint crc = 0)
    {
        crc = ~crc;
        foreach (var value in data)
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);

        return ~crc;
    }

    private static MemoryStream Compress(byte[] rgba, int width, int height)
    {
        var compressed = new MemoryStream();
        using var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true);
        int stride = width * BytesPerPixel;

        // Every scanline starts with its filter type; 0 means the bytes are stored as they are.
        for (int y = 0; y < height; y++)
        {
            zlib.Write(NoFilter);
            zlib.Write(rgba, y * stride, stride);
        }

        return compressed;
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        output.Write(type);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(data, Crc32(type)));
        output.Write(number);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < table.Length; n++)
        {
            uint value = n;
            for (int bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;

            table[n] = value;
        }

        return table;
    }
}
