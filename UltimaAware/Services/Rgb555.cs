namespace UltimaAware.Services;

/// <summary>Unpacks the 16-bit 5-5-5 colors used by several UO image formats. Bit 15 is ignored.</summary>
internal static class Rgb555
{
    public const ushort Black = 0;
    public const ushort White = 0x7FFF;

    public static (byte R, byte G, byte B) ToRgb888(ushort color) =>
        ((byte)(((color >> 10) & 0x1F) * 255 / 31),
         (byte)(((color >> 5) & 0x1F) * 255 / 31),
         (byte)((color & 0x1F) * 255 / 31));

    /// <summary>Sets one fully opaque pixel of an RGBA buffer.</summary>
    public static void WriteOpaque(byte[] rgba, int pixelIndex, ushort color)
    {
        int offset = pixelIndex * 4;
        (rgba[offset], rgba[offset + 1], rgba[offset + 2]) = ToRgb888(color);
        rgba[offset + 3] = 255;
    }
}
