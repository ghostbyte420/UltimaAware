using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Visual reference data: hue palettes and the skill list. Read-only.</summary>
[McpServerToolType]
internal static class VisualTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Gets one hue from hues.mul: its name, table range and 32 colors as #RRGGBB.")]
    public static string GetHue(
        [Description("Full path to hues.mul.")] string huesFilePath,
        [Description("1-based hue ID (0 means 'no hue' and is not stored in the file).")] int hueId)
    {
        PathGuard.RequireFullyQualified(huesFilePath);

        if (!File.Exists(huesFilePath))
            return "File not found: " + huesFilePath;

        if (hueId < 1)
            return "hueId must be 1 or greater (0 means no hue).";

        try
        {
            var hue = HuesReader.GetHue(huesFilePath, hueId);
            var text = new StringBuilder();
            text.AppendLine(Invariant, $"Hue {hue.HueId}: \"{hue.Name}\" (tableStart={hue.TableStart}, tableEnd={hue.TableEnd})");

            for (int i = 0; i < hue.Colors.Count; i++)
                text.AppendLine(Invariant, $"  [{i}] {Hex(hue.Colors[i])}");

            return text.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to read hue {hueId}: {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Searches hue names in hues.mul and returns each match's ID, name and middle color.")]
    public static string SearchHues(
        [Description("Full path to hues.mul.")] string huesFilePath,
        [Description("Text to search for in hue names. Not empty.")] string searchText)
    {
        PathGuard.RequireFullyQualified(huesFilePath);

        if (!File.Exists(huesFilePath))
            return "File not found: " + huesFilePath;

        if (string.IsNullOrWhiteSpace(searchText))
            return "searchText must not be empty.";

        try
        {
            var matches = HuesReader.FindByName(huesFilePath, searchText);
            if (matches.Count == 0)
                return $"No hues found matching '{searchText}'.";

            var text = new StringBuilder();
            foreach (var hue in matches)
                text.AppendLine(Invariant, $"Hue {hue.HueId}: \"{hue.Name}\" (mid color {Hex(hue.Colors[hue.Colors.Count / 2])})");

            return text.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Failed to search hues: " + ex.Message;
        }
    }

    [McpServerTool]
    [Description("Lists every client skill name and whether it has an action button, from Skills.idx and skills.mul.")]
    public static string ListSkills(
        [Description("Full path to Skills.idx.")] string skillsIdxFilePath,
        [Description("Full path to skills.mul.")] string skillsMulFilePath)
    {
        PathGuard.RequireFullyQualified(skillsIdxFilePath);
        PathGuard.RequireFullyQualified(skillsMulFilePath);

        if (!File.Exists(skillsIdxFilePath))
            return "File not found: " + skillsIdxFilePath;

        if (!File.Exists(skillsMulFilePath))
            return "File not found: " + skillsMulFilePath;

        try
        {
            var skills = SkillsReader.ReadAll(skillsIdxFilePath, skillsMulFilePath);
            var text = new StringBuilder();
            text.AppendLine(Invariant, $"Total skills: {skills.Count}");

            foreach (var skill in skills)
                text.AppendLine(Invariant, $"#{skill.SkillId}: \"{skill.Name}\" (hasAction={skill.HasAction})");

            return text.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Failed to read skills: " + ex.Message;
        }
    }

    private static string Hex(HueColor color) => string.Create(Invariant, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
}
