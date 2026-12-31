using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Read-only helpers for MapCreator XML facet data (Terrain.xml and Transitions/*.xml).
/// A HashKey is 18 hex characters = nine 2-character terrain IDs, in the order MapCreator reads a 3x3 area.
/// </summary>
[McpServerToolType]
internal static class MapCreatorXmlTools
{
    private const int MaxIssuesLimit = 1000;
    private const int MaxReportedFiles = 200;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private sealed record FileCheck(int Rules, List<string> Issues);

    [McpServerTool]
    [Description("Runs the transition XML check on EVERY .xml file under a Transitions folder (recursive) and returns one summary line per file plus the first few issues of each file that has any. Read-only.")]
    public static string ValidateTransitionFolder(
        [Description("Full path to MapCreator's Terrain.xml.")] string terrainXmlPath,
        [Description("Full path to the Transitions folder.")] string transitionsFolderPath,
        [Description("Max issues to show per file, 1-1000 (default 3).")] int issuesPerFile = 3)
    {
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(transitionsFolderPath);
        if (!File.Exists(terrainXmlPath))
            return $"Terrain.xml not found: {terrainXmlPath}";
        if (!Directory.Exists(transitionsFolderPath))
            return $"Folder not found: {transitionsFolderPath}";
        if (issuesPerFile < 1 || issuesPerFile > MaxIssuesLimit)
            return "issuesPerFile must be between 1 and 1000.";

        try
        {
            var terrains = TransitionTemplate.LoadTerrainNames(terrainXmlPath);
            var files = MapCreatorXml.ListXmlFiles(transitionsFolderPath);
            var sb = new StringBuilder();
            int clean = 0, dirty = 0, broken = 0;
            foreach (var (full, relative) in files)
            {
                var report = new StringBuilder();
                try
                {
                    var check = Check(terrains, full);
                    if (check.Issues.Count == 0)
                    {
                        clean++;
                        continue;
                    }
                    dirty++;
                    report.Append('[').Append(relative).Append("] ").AppendLine(Header(full, check));
                    AddIssues(report, check, issuesPerFile, "    ");
                }
                catch (Exception ex) when (MapSource.IsReadError(ex))
                {
                    broken++;
                    report.Append('[').Append(relative).Append("] UNREADABLE: ").AppendLine(ex.Message);
                }
                if (dirty + broken <= MaxReportedFiles)
                    sb.Append(report);
            }
            if (dirty + broken > MaxReportedFiles)
                sb.AppendLine(Invariant, $"(+{dirty + broken - MaxReportedFiles} more files with problems not shown.)");
            return string.Create(Invariant,
                $"Checked {files.Count} files: {clean} clean, {dirty} with issues, {broken} unreadable.\n{sb}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Check failed: " + ex.Message;
        }
    }

    [McpServerTool]
    [Description("Decodes a MapCreator transition HashKey: 18 hex chars = nine 2-char hex terrain IDs, shown with Terrain.xml names as a 3x3 grid (positions 0-8). Read-only.")]
    public static string DecodeTransitionHashKey(
        [Description("Full path to MapCreator's Terrain.xml.")] string terrainXmlPath,
        [Description("The 18-character HashKey, e.g. 282828282828282828.")] string hashKey)
    {
        PathGuard.RequireFullyQualified(terrainXmlPath);
        if (!File.Exists(terrainXmlPath))
            return $"Terrain.xml not found: {terrainXmlPath}";

        string key = (hashKey ?? "").Trim();
        if (!MapCreatorXml.TryParseKey(key, out var ids))
            return string.Create(Invariant,
                $"Not a valid HashKey: need exactly 18 hex characters (9 x 2), got {key.Length} chars '{key}'.");

        Dictionary<int, string> names;
        try
        {
            names = TransitionTemplate.LoadTerrainNames(terrainXmlPath);
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Check failed: " + ex.Message;
        }

        var sb = new StringBuilder();
        sb.AppendLine(Invariant, $"HashKey {key} (positions 0-8, left-to-right then down):");
        for (int i = 0; i < 9; i++)
        {
            string name = names.TryGetValue(ids[i], out var found) ? found : "UNKNOWN (not in Terrain.xml)";
            sb.AppendLine(Invariant, $"  [{i}] hex {ids[i]:X2} = ID {ids[i]} = {name}");
        }

        int distinct = ids.Distinct().Count();
        sb.AppendLine(distinct == 1
            ? "All nine positions are the same terrain: a plain fill rule, not a border."
            : string.Create(Invariant, $"{distinct} different terrains: this is a transition/border rule."));
        return sb.ToString();
    }

    [McpServerTool]
    [Description("Checks one MapCreator Transitions XML file for problems: bad/short HashKeys, terrain IDs missing from Terrain.xml, duplicate HashKeys, rules with no MapTile art IDs, and tile IDs that are not numbers (decimal or 0x hex). Read-only; reports up to maxIssues.")]
    public static string ValidateTransitionXml(
        [Description("Full path to MapCreator's Terrain.xml.")] string terrainXmlPath,
        [Description("Full path to a Transitions XML file, e.g. Common.xml.")] string transitionXmlPath,
        [Description("Maximum issues to list, 1-1000 (default 50).")] int maxIssues = 50)
    {
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(transitionXmlPath);
        if (!File.Exists(terrainXmlPath))
            return $"Terrain.xml not found: {terrainXmlPath}";
        if (!File.Exists(transitionXmlPath))
            return $"Transition XML not found: {transitionXmlPath}";
        if (maxIssues < 1 || maxIssues > MaxIssuesLimit)
            return "maxIssues must be between 1 and 1000.";

        try
        {
            var check = Check(TransitionTemplate.LoadTerrainNames(terrainXmlPath), transitionXmlPath);
            var sb = new StringBuilder();
            sb.AppendLine(Header(transitionXmlPath, check));
            AddIssues(sb, check, maxIssues, "");
            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Check failed: " + ex.Message;
        }
    }

    private static string Header(string path, FileCheck check) =>
        string.Create(Invariant, $"{Path.GetFileName(path)}: {check.Rules} rules, {check.Issues.Count} issue(s).");

    private static void AddIssues(StringBuilder sb, FileCheck check, int limit, string indent)
    {
        foreach (var line in check.Issues.Take(limit))
            sb.Append(indent).AppendLine(line);
        if (check.Issues.Count > limit)
            sb.Append(indent).AppendLine(Invariant, $"... {check.Issues.Count - limit} more not shown.");
    }

    private static FileCheck Check(Dictionary<int, string> terrains, string transitionXmlPath)
    {
        var issues = new List<string>();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int rules = 0;

        foreach (var info in MapCreatorXml.LoadDocument(transitionXmlPath).Descendants("TransInfo"))
        {
            rules++;
            string description = (string?)info.Attribute("Description") ?? "(no description)";
            string key = ((string?)info.Attribute("HashKey") ?? "").Trim();

            if (!MapCreatorXml.TryParseKey(key, out var ids))
            {
                issues.Add($"BAD KEY   '{description}': HashKey '{key}' is not 18 hex characters.");
            }
            else
            {
                foreach (int id in ids.Distinct().Where(i => !terrains.ContainsKey(i)))
                    issues.Add(string.Create(Invariant,
                        $"UNKNOWN ID '{description}': terrain ID {id} (hex {id:X2}) is not in Terrain.xml."));
            }

            if (key.Length > 0 && !seen.TryAdd(key, description))
                issues.Add($"DUPLICATE '{description}' repeats HashKey {key} already used by '{seen[key]}'.");

            var tiles = info.Descendants("MapTile").Concat(info.Descendants("StaticTile")).ToList();
            if (tiles.Count == 0 && info.Attribute("File") is null)
                issues.Add($"EMPTY     '{description}': no MapTile, StaticTile or File art defined.");

            foreach (var tile in tiles)
            {
                string? value = (string?)tile.Attribute("TileID") ?? (string?)tile.Attribute("MapTile")
                    ?? (string?)tile.Attribute("StaticTile");
                if (MapCreatorXml.ParseTileId(value) < 0)
                    issues.Add($"BAD TILE  '{description}': {tile.Name.LocalName} has missing/non-numeric art ID '{value}'.");
            }
        }
        return new FileCheck(rules, issues);
    }
}
