using System.Globalization;

namespace UltimaAware.Services;

/// <summary>Broad animation category of a body, as written in mobtypes.txt.</summary>
internal enum MobType
{
    Monster = 0,
    Sea = 1,
    Animal = 2,
    Human = 3,
    Equipment = 4
}

/// <summary>One mobtypes.txt line: a body's category and its flag bits.</summary>
internal sealed record MobTypeEntry(int Body, MobType Type, uint Flags);

/// <summary>
/// Reads mobtypes.txt, which lists each body's category and flags. Flag 0x10000 marks a body
/// stored in AnimationFrame*.uop instead of the classic Anim*.mul files.
/// </summary>
internal static class MobTypesReader
{
    public const uint UopBodyFlag = 0x10000;

    // In MobType order.
    private static readonly string[] TypeNames = ["monster", "sea_monster", "animal", "human", "equipment"];
    private static readonly char[] Separators = ['\t', ' '];

    public static Dictionary<int, MobTypeEntry> ReadAll(string mobTypesTxtPath)
    {
        var results = new Dictionary<int, MobTypeEntry>();
        if (!File.Exists(mobTypesTxtPath))
            return results;

        foreach (var line in File.ReadLines(mobTypesTxtPath))
        {
            if (Parse(line.Trim()) is { } entry)
                results[entry.Body] = entry;
        }

        return results;
    }

    public static bool IsUopBody(string mobTypesTxtPath, int body) =>
        ReadAll(mobTypesTxtPath).TryGetValue(body, out var entry) && (entry.Flags & UopBodyFlag) != 0;

    // Lines that do not read as "<body> <type> <hex flags>" are skipped.
    private static MobTypeEntry? Parse(string line)
    {
        if (line.Length == 0 || !char.IsAsciiDigit(line[0]))
            return null;

        var parts = line.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int body))
            return null;

        var flagText = parts[2];
        int comment = flagText.IndexOf('#', StringComparison.Ordinal);
        if (comment >= 0)
            flagText = flagText[..comment];

        flagText = flagText.Replace("0x", "", StringComparison.OrdinalIgnoreCase);
        if (!uint.TryParse(flagText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint flags))
            return null;

        int type = Array.FindIndex(TypeNames, name => name.Equals(parts[1], StringComparison.OrdinalIgnoreCase));
        return type < 0 ? null : new MobTypeEntry(body, (MobType)type, flags);
    }
}
