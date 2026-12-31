using System.Globalization;
using System.Text;

namespace UltimaAware.Services;

internal sealed record AuditResult(bool Ok, string Report, int Files, int Delete, int Redo, int Keep);

/// <summary>
/// Read-only audit of transition XML against Terrain.xml. Each file is KEEP, REDO (some rules broken)
/// or DELETE-CANDIDATE (empty, or every rule broken). Writes AUDIT.md into a new or empty folder.
/// </summary>
internal static class TransitionAudit
{
    private const int MaxListedDuplicates = 500;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static AuditResult Run(string transitionsFolder, string terrainXmlPath, string outputFolder)
    {
        if (!Directory.Exists(transitionsFolder))
            return Fail("Transitions folder not found: " + transitionsFolder);
        if (!File.Exists(terrainXmlPath))
            return Fail("Terrain.xml not found: " + terrainXmlPath);
        var folderProblem = MapCreatorXml.OutputFolderProblem(outputFolder);
        if (folderProblem is not null)
            return Fail(folderProblem);

        var terrains = MapCreatorXml.LoadTerrains(terrainXmlPath);
        var terrainIds = terrains.Select(t => t.Id).ToHashSet();

        var perFile = new List<(string Label, int Total, int Broken, int NoTiles, SortedSet<int> Missing)>();
        var all = new List<TransEntry>();
        var missingUse = new SortedDictionary<int, int>();
        foreach (var (full, label) in MapCreatorXml.ListXmlFiles(transitionsFolder))
        {
            var entries = MapCreatorXml.LoadTransitionFile(full, label);
            all.AddRange(entries);
            int broken = 0, noTiles = 0;
            var missing = new SortedSet<int>();
            foreach (var e in entries)
            {
                bool bad = false;
                if (MapCreatorXml.TryParseKey(e.HashKey, out var ids))
                {
                    foreach (var id in ids.Distinct().Where(i => !terrainIds.Contains(i)))
                    {
                        missing.Add(id);
                        missingUse[id] = missingUse.GetValueOrDefault(id) + 1;
                        bad = true;
                    }
                }
                else
                {
                    bad = true;
                }
                if (e.MapTiles.Count == 0)
                    noTiles++;
                if (bad)
                    broken++;
            }
            perFile.Add((label, entries.Count, broken, noTiles, missing));
        }

        var duplicates = MapCreatorXml.FindDuplicates(all);
        var deleteList = perFile.Where(p => p.Total == 0 || p.Broken == p.Total).ToList();
        var redoList = perFile.Where(p => p.Broken > 0 && p.Broken < p.Total).ToList();
        var noTileList = perFile.Where(p => p.NoTiles > 0 && p.Broken == 0).ToList();
        int keep = perFile.Count - deleteList.Count - redoList.Count;

        var sb = new StringBuilder();
        sb.AppendLine("# Transition XML audit");
        sb.AppendLine();
        sb.AppendLine(Invariant, $"Files: {perFile.Count}. Rules: {all.Count}. Terrains in Terrain.xml: {terrains.Count}.");
        sb.AppendLine(Invariant, $"KEEP {keep}, REDO {redoList.Count}, DELETE-CANDIDATE {deleteList.Count}, duplicate keys {duplicates.Count}, files with rules lacking MapTiles {noTileList.Count}.");
        sb.AppendLine("Originals were not modified. Nothing here is deleted for you.");
        sb.AppendLine();
        sb.AppendLine("## Terrain IDs used in HashKeys but missing from Terrain.xml");
        sb.AppendLine("HashKey values are Terrain.xml group IDs (hex pairs), not land or static tile IDs.");
        if (missingUse.Count == 0)
            sb.AppendLine("None.");
        foreach (var kv in missingUse)
            sb.AppendLine(Invariant, $"- {kv.Key:X2} (decimal {kv.Key}): used in {kv.Value} rule(s)");

        AppendSection(sb, "## DELETE-CANDIDATE (empty, or every rule is broken)", deleteList.Select(p => Line(p.Label, p.Broken, p.Total, p.Missing)));
        AppendSection(sb, "## REDO (some rules broken)", redoList.Select(p => Line(p.Label, p.Broken, p.Total, p.Missing)));
        AppendSection(sb, "## Rules with no MapTiles (compiler falls back to Terrain.xml TileID)",
            noTileList.Select(p => string.Create(Invariant, $"- {p.Label}: {p.NoTiles} rule(s)")));
        AppendSection(sb, "## Duplicate keys (first wins, the later copy is ignored)",
            duplicates.Take(MaxListedDuplicates).Select(d => $"- {d.HashKey}: kept in {d.WinnerFile}, ignored in {d.LoserFile}"));
        if (duplicates.Count > MaxListedDuplicates)
            sb.AppendLine(Invariant, $"(+{duplicates.Count - MaxListedDuplicates} more)");

        Directory.CreateDirectory(outputFolder);
        var reportPath = Path.Combine(outputFolder, "AUDIT.md");
        File.WriteAllText(reportPath, sb.ToString());
        var summary = string.Create(Invariant,
            $"Files {perFile.Count}: KEEP {keep}, REDO {redoList.Count}, DELETE-CANDIDATE {deleteList.Count}; duplicate keys {duplicates.Count}; missing terrain IDs {missingUse.Count}. Wrote {reportPath}. Originals untouched.");
        return new AuditResult(true, summary, perFile.Count, deleteList.Count, redoList.Count, keep);

        static AuditResult Fail(string message) => new(false, message, 0, 0, 0, 0);
    }

    private static void AppendSection(StringBuilder sb, string heading, IEnumerable<string> lines)
    {
        sb.AppendLine();
        sb.AppendLine(heading);
        bool any = false;
        foreach (var line in lines)
        {
            sb.AppendLine(line);
            any = true;
        }
        if (!any)
            sb.AppendLine("None.");
    }

    private static string Line(string label, int broken, int total, SortedSet<int> missing)
    {
        string ids = missing.Count == 0 ? "" : "; missing IDs " + string.Join(", ", missing.Select(i => i.ToString("X2", Invariant)));
        return string.Create(Invariant, $"- {label}: {broken}/{total} broken{ids}");
    }
}
