using System.Text;

namespace UltimaAware.Services;

/// <summary>One localized string: its cliloc number and text.</summary>
internal sealed record ClilocEntry(int Number, string Text);

/// <summary>
/// Reads Cliloc.* files: a 6-byte header, then records of number (int32), flag (byte),
/// length (uint16) and UTF-8 text.
/// </summary>
internal static class ClilocReader
{
    private const int HeaderSize = 6;
    private const int RecordHeaderSize = 7;
    private const long MaxFileSize = 64 * 1024 * 1024;

    /// <summary>Returns the entry with this number, or null.</summary>
    public static ClilocEntry? GetByNumber(string clilocFilePath, int number) =>
        ReadEntries(clilocFilePath).FirstOrDefault(entry => entry.Number == number);

    /// <summary>Returns entries whose text contains the search text, ignoring case.</summary>
    public static List<ClilocEntry> Search(string clilocFilePath, string searchText, int offset, int limit) =>
        [.. ReadEntries(clilocFilePath)
            .Where(entry => entry.Text.Contains(searchText, StringComparison.OrdinalIgnoreCase))
            .Skip(offset)
            .Take(limit)];

    // Entries are read one at a time; a cut off last record ends the list.
    private static IEnumerable<ClilocEntry> ReadEntries(string clilocFilePath)
    {
        using var stream = File.OpenRead(clilocFilePath);
        if (stream.Length > MaxFileSize)
            throw new InvalidDataException("The cliloc file is larger than 64 MB.");

        if (stream.Length < HeaderSize)
            throw new InvalidDataException("The cliloc file is shorter than its 6-byte header.");

        using var reader = new BinaryReader(stream);
        stream.Seek(HeaderSize, SeekOrigin.Begin);

        while (stream.Position + RecordHeaderSize <= stream.Length)
        {
            int number = reader.ReadInt32();
            reader.ReadByte();
            int length = reader.ReadUInt16();

            if (stream.Position + length > stream.Length)
                yield break;

            yield return new ClilocEntry(number, Encoding.UTF8.GetString(reader.ReadBytes(length)));
        }
    }
}
