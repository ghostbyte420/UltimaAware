using System.Text;

namespace UltimaAware.Services;

/// <summary>One sound: its stored name and a complete WAV file.</summary>
internal sealed record SoundEntry(int Id, string Name, byte[] WavData);

/// <summary>
/// Reads soundLegacyMUL.uop. Each entry is a 40-byte ASCII name followed by raw 16-bit mono
/// 44100 Hz samples, so the WAV header is added here.
/// </summary>
internal static class SoundReader
{
    public const int LastSearchedId = 0xFFF;

    private const int NameLength = 0x28;
    private const int WavHeaderLength = 44;
    private const int SampleRate = 44100;
    private const short Channels = 1;
    private const short BitsPerSample = 16;
    private const short BlockAlign = Channels * BitsPerSample / 8;

    public static SoundEntry? GetSound(string soundUopFilePath, int soundId)
    {
        var entry = UopFileReader.FindEntryByHash(UopFileReader.ReadEntries(soundUopFilePath), Hash(soundId));
        if (entry is null)
            return null;

        var data = UopFileReader.ReadEntryData(soundUopFilePath, entry);
        return data.Length < NameLength
            ? null
            : new SoundEntry(soundId, ReadName(data), BuildWav(data.AsSpan(NameLength)));
    }

    /// <summary>Sounds with IDs 0 to 0xFFF whose name contains the text.</summary>
    public static List<(int Id, string Name)> SearchNames(string soundUopFilePath, string searchText)
    {
        var entries = new Dictionary<ulong, UopEntry>();
        foreach (var entry in UopFileReader.ReadEntries(soundUopFilePath))
            entries.TryAdd(entry.Hash, entry);

        var results = new List<(int, string)>();
        for (int id = 0; id <= LastSearchedId; id++)
        {
            if (!entries.TryGetValue(Hash(id), out var entry))
                continue;

            var data = UopFileReader.ReadEntryData(soundUopFilePath, entry);
            if (data.Length < NameLength)
                continue;

            var name = ReadName(data);
            if (name.Contains(searchText, StringComparison.OrdinalIgnoreCase))
                results.Add((id, name));
        }

        return results;
    }

    private static ulong Hash(int soundId) => UopHashHelper.HashFileName(UopHashHelper.SoundFileName(soundId));

    // The name ends at the first zero byte.
    private static string ReadName(byte[] data)
    {
        var name = data.AsSpan(0, NameLength);
        int end = name.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end >= 0 ? name[..end] : name);
    }

    private static byte[] BuildWav(ReadOnlySpan<byte> samples)
    {
        var wav = new byte[WavHeaderLength + samples.Length];
        using var writer = new BinaryWriter(new MemoryStream(wav));

        writer.Write("RIFF"u8);
        writer.Write(WavHeaderLength - 8 + samples.Length);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16); // format block length
        writer.Write((short)1); // PCM
        writer.Write(Channels);
        writer.Write(SampleRate);
        writer.Write(SampleRate * BlockAlign);
        writer.Write(BlockAlign);
        writer.Write(BitsPerSample);
        writer.Write("data"u8);
        writer.Write(samples.Length);
        writer.Write(samples);

        return wav;
    }
}
