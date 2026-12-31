namespace UltimaAware.Services;

/// <summary>
/// Reads facetNN.mul, a black and white overview of one facet: int16 width, int16 height, then
/// per row an int32 byte count followed by (1-byte length, 16-bit color) runs. A color with
/// bit 15 set is white, otherwise black.
/// </summary>
internal static class FacetMapReader
{
    private const int RunSize = 3;

    /// <summary>Decodes the image, or null if the header has no usable size.</summary>
    public static ArtImage? GetFacetImage(string facetMulFilePath)
    {
        using var stream = File.OpenRead(facetMulFilePath);
        using var reader = new BinaryReader(stream);

        int width = reader.ReadInt16();
        int height = reader.ReadInt16();
        if (width <= 0 || height <= 0)
            return null;

        PngImageWriter.RequirePixelLimit(width, height);

        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height && stream.Position < stream.Length; y++)
        {
            int rowByteCount = reader.ReadInt32();
            if (rowByteCount < 0)
                throw new InvalidDataException("Facet row size is negative.");

            long rowEnd = stream.Position + rowByteCount;

            int x = 0;
            for (int run = 0; run < rowByteCount / RunSize && x < width && stream.Position < stream.Length; run++)
            {
                int end = Math.Min(x + reader.ReadByte(), width);
                ushort color = (reader.ReadUInt16() & 0x8000) != 0 ? Rgb555.White : Rgb555.Black;

                for (; x < end; x++)
                    Rgb555.WriteOpaque(rgba, y * width + x, color);
            }

            // Start the next row exactly where this one says it ends.
            if (rowEnd <= stream.Length)
                stream.Position = rowEnd;
        }

        return new ArtImage(width, height, rgba);
    }
}
