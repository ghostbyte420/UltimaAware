using System.Buffers.Binary;

namespace UltimaAware.Services;

/// <summary>
/// Reads radarcol.mul: a flat array of 16-bit 5-5-5 colors used by the radar map.
/// </summary>
internal static class RadarColorReader
{
    /// <summary>Gets the number of colors in the file.</summary>
    public static long GetCount(string radarColFilePath) => new FileInfo(radarColFilePath).Length / 2;

    /// <summary>Gets one color; the index must be below GetCount.</summary>
    public static (byte R, byte G, byte B) GetColor(string radarColFilePath, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        using var stream = File.OpenRead(radarColFilePath);
        stream.Seek(index * 2L, SeekOrigin.Begin);

        Span<byte> value = stackalloc byte[2];
        stream.ReadExactly(value);
        return Rgb555.ToRgb888(BinaryPrimitives.ReadUInt16LittleEndian(value));
    }
}
