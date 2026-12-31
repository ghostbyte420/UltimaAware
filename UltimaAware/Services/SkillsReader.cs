using System.Text;

namespace UltimaAware.Services;

/// <summary>One skill from skills.mul: its index, name and whether it has an action button.</summary>
internal sealed record SkillEntry(int SkillId, string Name, bool HasAction);

/// <summary>Reads the Skills.idx and skills.mul pair.</summary>
internal static class SkillsReader
{
    private const long MaxIndexSize = 1024 * 1024;

    /// <summary>Reads every used skill entry.</summary>
    public static List<SkillEntry> ReadAll(string skillsIdxFilePath, string skillsMulFilePath)
    {
        if (new FileInfo(skillsIdxFilePath).Length > MaxIndexSize)
            throw new InvalidDataException("Skills.idx is larger than 1 MB.");

        var skills = new List<SkillEntry>();
        foreach (var entry in MulIdxReader.ReadIndex(skillsIdxFilePath))
        {
            // One flag byte, then the name. ReadIndex only returns entries with data.
            var data = MulIdxReader.ReadEntryData(skillsMulFilePath, entry);
            var name = Encoding.ASCII.GetString(data, 1, data.Length - 1).TrimEnd('\0');
            skills.Add(new SkillEntry(entry.Index, name, data[0] != 0));
        }

        return skills;
    }
}
