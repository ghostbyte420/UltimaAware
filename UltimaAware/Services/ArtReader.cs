namespace UltimaAware.Services;

/// <summary>Decoded RGBA pixel buffer for one art tile.</summary>
internal sealed record ArtImage(int Width, int Height, byte[] Rgba);

/// <summary>
/// Decodes UO art tiles. Land tiles (ID below 0x4000) are headerless 44x44 diamonds. Item
/// tiles (ID 0x4000 and up) have width, height, a per-row offset table, then runs of
/// 16-bit A1R5G5B5 pixels.
/// </summary>
internal static class ArtReader
{
    private const int LandTileSize = 44;
    private const int ItemTileStart = 0x4000;
    private const int MaxItemSide = 4096;

    /// <summary>Decodes one art tile from artLegacyMUL.uop, or null if it has no entry.</summary>
    public static ArtImage? GetArtTile(string artUopFilePath, int tileId)
    {
        var entries = UopFileReader.ReadEntries(artUopFilePath);
        var hash = UopHashHelper.HashFileName(UopHashHelper.ArtFileName(tileId));
        var entry = UopFileReader.FindEntryByHash(entries, hash);
        return entry is null ? null : Decode(tileId, UopFileReader.ReadEntryData(artUopFilePath, entry));
    }

    /// <summary>Decodes one art tile from art.mul and artidx.mul, or null if it has no entry.</summary>
    public static ArtImage? GetArtTileMul(string artIdxFilePath, string artMulFilePath, int tileId)
    {
        var entry = MulIdxReader.ReadEntryAt(artIdxFilePath, tileId);
        return entry is null ? null : Decode(tileId, MulIdxReader.ReadEntryData(artMulFilePath, entry));
    }

    private static ArtImage Decode(int tileId, byte[] data)
        => tileId < ItemTileStart ? DecodeLandTile(data) : DecodeItemTile(data);

    private static ArtImage DecodeLandTile(byte[] data)
    {
        // Row widths run 2, 4, 6 ... 44, 44 ... 2, each row centered.
        const int size = LandTileSize;
        var rgba = new byte[size * size * 4];

        int pos = 0;
        for (int y = 0; y < size; y++)
        {
            int rowWidth = y < size / 2 ? (y + 1) * 2 : (size - y) * 2;
            int rowStart = (size - rowWidth) / 2;

            for (int x = 0; x < rowWidth && pos + 1 < data.Length; x++)
            {
                ushort color = (ushort)(data[pos] | (data[pos + 1] << 8));
                pos += 2;
                WritePixel(rgba, size, rowStart + x, y, color, color != 0);
            }
        }

        return new ArtImage(size, size, rgba);
    }

    private static ArtImage DecodeItemTile(byte[] data)
    {
        if (data.Length < 8)
            throw new InvalidDataException("Item art data too short to contain a header.");

        int width = data[4] | (data[5] << 8);
        int height = data[6] | (data[7] << 8);

        if (width <= 0 || height <= 0 || width > MaxItemSide || height > MaxItemSide)
            throw new InvalidDataException($"Implausible item art dimensions ({width}x{height}); refusing to render potentially garbage data.");

        // Row offsets are counted in ushorts from just past the offset table.
        int start = height + 4;
        var lookups = new int[height];
        for (int i = 0; i < height; i++)
        {
            if (!TryReadUshort(data, 4 + i, out int rowOffset))
                throw new InvalidDataException("Item art lookup table extends past end of data.");

            lookups[i] = start + rowOffset;
        }

        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            DecodeItemRow(data, lookups[y], rgba, width, y);

        return new ArtImage(width, height, rgba);
    }

    private static void DecodeItemRow(byte[] data, int position, byte[] rgba, int width, int y)
    {
        int x = 0;

        // Ends at the (0, 0) terminator or at the end of the data: position only moves forward.
        while (TryReadUshort(data, position, out int xOffset) && TryReadUshort(data, position + 1, out int xRun))
        {
            position += 2;
            if (xOffset + xRun == 0 || xOffset > width)
                return;

            x += xOffset;
            if (xOffset + xRun > width)
                return;

            int end = x + xRun;
            for (; x < end; x++, position++)
            {
                if (!TryReadUshort(data, position, out int color))
                    break;

                WritePixel(rgba, width, x, y, (ushort)(color ^ 0x8000), opaque: true);
            }
        }
    }

    private static bool TryReadUshort(byte[] data, int ushortIndex, out int value)
    {
        int byteOffset = ushortIndex * 2;
        if (byteOffset + 2 > data.Length)
        {
            value = 0;
            return false;
        }

        value = data[byteOffset] | (data[byteOffset + 1] << 8);
        return true;
    }

    private static void WritePixel(byte[] rgba, int width, int x, int y, ushort color, bool opaque)
    {
        // A pixel past the right edge would otherwise wrap onto the next row.
        if (x < 0 || y < 0 || x >= width)
            return;

        int i = (y * width + x) * 4;
        if (i + 3 >= rgba.Length)
            return;

        rgba[i + 0] = (byte)(((color >> 10) & 0x1F) * 255 / 31);
        rgba[i + 1] = (byte)(((color >> 5) & 0x1F) * 255 / 31);
        rgba[i + 2] = (byte)((color & 0x1F) * 255 / 31);
        rgba[i + 3] = (byte)(opaque ? 255 : 0);
    }
}
