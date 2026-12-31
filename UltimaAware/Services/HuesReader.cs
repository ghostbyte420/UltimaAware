using System.Text;

namespace UltimaAware.Services;

/// <summary>One color, scaled up from UO's 5 bits per channel.</summary>
internal sealed record HueColor(byte R, byte G, byte B);

/// <summary>One hue from hues.mul: 32 shades and a name.</summary>
internal sealed record HueEntry(int HueId, string Name, int TableStart, int TableEnd, IReadOnlyList<HueColor> Colors);

/// <summary>
/// Reads hues.mul: groups of 8 hues, each group behind a 4-byte header. Hue IDs are 1-based
/// because 0 means "no hue".
/// </summary>
internal static class HuesReader
{
    private const int ColorsPerHue = 32;
    private const int HuesPerGroup = 8;
    private const int NameLength = 20;
    private const int GroupHeaderSize = 4;
    private const int HueSize = ColorsPerHue * 2 + 2 + 2 + NameLength;
    private const int GroupSize = GroupHeaderSize + HuesPerGroup * HueSize;
    private const long MaxFileSize = 8 * 1024 * 1024;

    /// <summary>Reads every hue of every complete group.</summary>
    public static List<HueEntry> ReadAll(string huesFilePath)
    {
        using var stream = Open(huesFilePath);
        using var reader = new BinaryReader(stream);
        int count = (int)(stream.Length / GroupSize) * HuesPerGroup;

        var hues = new List<HueEntry>(count);
        for (int index = 0; index < count; index++)
            hues.Add(ReadHue(reader, index));

        return hues;
    }

    /// <summary>Reads one hue by its 1-based ID.</summary>
    public static HueEntry GetHue(string huesFilePath, int hueId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hueId, 1);

        using var stream = Open(huesFilePath);
        if (Offset(hueId - 1) + HueSize > stream.Length)
            throw new InvalidDataException($"Hue ID {hueId} is beyond the end of hues.mul.");

        using var reader = new BinaryReader(stream);
        return ReadHue(reader, hueId - 1);
    }

    /// <summary>Hues whose name contains the text, ignoring case.</summary>
    public static List<HueEntry> FindByName(string huesFilePath, string searchText) =>
        ReadAll(huesFilePath).FindAll(h => h.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase));

    private static FileStream Open(string huesFilePath)
    {
        var stream = File.OpenRead(huesFilePath);
        if (stream.Length <= MaxFileSize)
            return stream;

        stream.Dispose();
        throw new InvalidDataException("hues.mul is larger than 8 MB.");
    }

    private static long Offset(int index) =>
        (long)(index / HuesPerGroup) * GroupSize + GroupHeaderSize + index % HuesPerGroup * HueSize;

    private static HueEntry ReadHue(BinaryReader reader, int index)
    {
        reader.BaseStream.Seek(Offset(index), SeekOrigin.Begin);

        var colors = new HueColor[ColorsPerHue];
        for (int c = 0; c < ColorsPerHue; c++)
        {
            var (r, g, b) = Rgb555.ToRgb888(reader.ReadUInt16());
            colors[c] = new HueColor(r, g, b);
        }

        int tableStart = reader.ReadUInt16();
        int tableEnd = reader.ReadUInt16();

        var name = reader.ReadBytes(NameLength);
        int end = Array.IndexOf(name, (byte)0);
        var text = Encoding.ASCII.GetString(name, 0, end >= 0 ? end : name.Length);

        return new HueEntry(index + 1, text, tableStart, tableEnd, colors);
    }
}
