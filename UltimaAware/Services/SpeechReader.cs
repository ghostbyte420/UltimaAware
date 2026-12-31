using System.Buffers.Binary;
using System.Text;

namespace UltimaAware.Services;

/// <summary>One speech keyword.</summary>
internal sealed record SpeechEntry(int Id, string Keyword);

/// <summary>
/// Reads speech.mul: records of id (uint16), length (uint16) and ASCII text.
/// Unlike most UO files, both numbers are big-endian.
/// </summary>
internal static class SpeechReader
{
    private const long MaxFileSize = 16 * 1024 * 1024;

    /// <summary>Returns every keyword that contains the search text, ignoring case.</summary>
    public static List<SpeechEntry> Search(string speechMulFilePath, string searchText) =>
        ReadAll(speechMulFilePath).FindAll(e => e.Keyword.Contains(searchText, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads every record; a cut off last record ends the list.</summary>
    public static List<SpeechEntry> ReadAll(string speechMulFilePath)
    {
        using var stream = File.OpenRead(speechMulFilePath);
        if (stream.Length > MaxFileSize)
            throw new InvalidDataException("speech.mul is larger than 16 MB.");

        using var reader = new BinaryReader(stream);
        var entries = new List<SpeechEntry>();

        while (stream.Position + 4 <= stream.Length)
        {
            int id = BinaryPrimitives.ReadUInt16BigEndian(reader.ReadBytes(2));
            int length = BinaryPrimitives.ReadUInt16BigEndian(reader.ReadBytes(2));

            if (stream.Position + length > stream.Length)
                break;

            entries.Add(new SpeechEntry(id, Encoding.ASCII.GetString(reader.ReadBytes(length))));
        }

        return entries;
    }
}
