using System.Buffers.Binary;

namespace UltimaAware.Services;

/// <summary>
/// Reads texmaps.mul and texidx.mul: square 16-bit ground textures, 64x64, or 128x128 when the
/// idx "extra" field is not zero.
/// </summary>
internal static class TextureReader
{
    /// <summary>Decodes one texture, or null if it has no entry or too little data.</summary>
    public static ArtImage? GetTexture(string texIdxFilePath, string texMapsMulFilePath, int textureId)
    {
        var entry = MulIdxReader.ReadEntryAt(texIdxFilePath, textureId);
        if (entry is null)
            return null;

        int side = entry.Extra == 0 ? 64 : 128;
        var data = MulIdxReader.ReadEntryData(texMapsMulFilePath, entry);
        if (data.Length < side * side * 2)
            return null;

        var rgba = new byte[side * side * 4];
        for (int i = 0; i < side * side; i++)
            Rgb555.WriteOpaque(rgba, i, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i * 2)));

        return new ArtImage(side, side, rgba);
    }
}
