namespace UltimaAware.Services;

/// <summary>
/// Reads Multimap.rle, the black and white world overview: int32 width, int32 height, then one
/// byte per run (low 7 bits the length, high bit set for black).
/// </summary>
internal static class MultiMapReader
{
    /// <summary>Decodes the image, or null if the header has no usable size.</summary>
    public static ArtImage? GetMultiMap(string multiMapRleFilePath)
    {
        using var stream = File.OpenRead(multiMapRleFilePath);
        using var reader = new BinaryReader(stream);

        int width = reader.ReadInt32();
        int height = reader.ReadInt32();
        if (width <= 0 || height <= 0)
            return null;

        PngImageWriter.RequirePixelLimit(width, height);

        var rgba = new byte[width * height * 4];
        int total = width * height;
        int pixel = 0;
        int run;

        // Pixels the data does not reach stay transparent.
        while (pixel < total && (run = stream.ReadByte()) >= 0)
        {
            ushort color = (run & 0x80) != 0 ? Rgb555.Black : Rgb555.White;
            for (int end = Math.Min(pixel + (run & 0x7F), total); pixel < end; pixel++)
                Rgb555.WriteOpaque(rgba, pixel, color);
        }

        return new ArtImage(width, height, rgba);
    }
}
