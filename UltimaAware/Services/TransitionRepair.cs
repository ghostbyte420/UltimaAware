using System.Globalization;
using System.Text;

namespace UltimaAware.Services;

internal sealed record RepairResult(bool Ok, string Report, int FilesWritten, int Dropped, int Trimmed, int Filled);

/// <summary>
/// Conservative repair of transition XML: only fixes what is provably broken (malformed keys, later
/// duplicates, out-of-range tile refs). Missing keys are added only from caller fills.
/// </summary>
internal static class TransitionRepair
{
    public const string CustomSubPath = @"XMLFacetData\Custom\Transitions";
    public const string FillsFileName = "RepairFills.xml";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Fill line format: HashKey|Description|mapTileIds(comma)|staticIds(comma, optional).</summary>
    public static bool TryParseFill(string line, ISet<int> terrainIds, out TransEntry? entry, out string error)
    {
        entry = null;
        error = "";
        var parts = line.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length < 3)
        {
            error = "needs HashKey|Description|mapTileIds[|staticIds]";
            return false;
        }

        var key = parts[0].ToUpperInvariant();
        if (!MapCreatorXml.TryParseKey(key, out var ids))
        {
            error = "HashKey must be 18 hex characters";
            return false;
        }
        var unknown = ids.Where(i => !terrainIds.Contains(i)).Take(1).ToList();
        if (unknown.Count > 0)
        {
            error = "terrain ID " + unknown[0].ToString(Invariant) + " is not in Terrain.xml";
            return false;
        }

        var maps = MapCreatorXml.ParseTileList(parts[2], out var mapError);
        if (mapError is not null)
        {
            error = mapError;
            return false;
        }
        var statics = MapCreatorXml.ParseTileList(parts.Length > 3 ? parts[3] : "", out var staticError);
        if (staticError is not null)
        {
            error = staticError;
            return false;
        }

        var candidate = new TransEntry("", parts[1], key, maps, statics, null);
        var errors = MapCreatorXml.Validate(candidate, terrainIds);
        if (errors.Count > 0)
        {
            error = errors[0];
            return false;
        }
        entry = candidate;
        return true;
    }

    public static RepairResult Run(string transitionsFolder, string terrainXmlPath, string outputFolder,
        IEnumerable<string> fillLines, Func<int, string?>? commentFor)
    {
        if (!Directory.Exists(transitionsFolder))
            return Fail("Transitions folder not found: " + transitionsFolder);
        if (!File.Exists(terrainXmlPath))
            return Fail("Terrain.xml not found: " + terrainXmlPath);
        var folderProblem = MapCreatorXml.OutputFolderProblem(outputFolder);
        if (folderProblem is not null)
            return Fail(folderProblem);

        var terrainIds = MapCreatorXml.LoadTerrains(terrainXmlPath).Select(t => t.Id).ToHashSet();
        var sources = MapCreatorXml.ListXmlFiles(transitionsFolder);
        var entries = sources.SelectMany(f => MapCreatorXml.LoadTransitionFile(f.Full, f.Relative)).ToList();

        var log = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<TransEntry>();
        var changedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int dropped = 0, trimmed = 0, unknownTerrain = 0;
        foreach (var e in entries)
        {
            if (!MapCreatorXml.TryParseKey(e.HashKey, out var ids))
            {
                dropped++;
                changedFiles.Add(e.File);
                log.AppendLine(Invariant, $"DROPPED malformed key '{e.HashKey}' in {e.File}");
                continue;
            }
            if (!seen.Add(e.HashKey))
            {
                dropped++;
                changedFiles.Add(e.File);
                log.AppendLine(Invariant, $"DROPPED duplicate key {e.HashKey} in {e.File} (compiler already ignores it)");
                continue;
            }

            var maps = e.MapTiles.Where(m => m.TileId is >= 0 and <= MapCreatorXml.MaxLandTileId).ToList();
            var statics = e.Statics.Where(s => s.TileId is >= 0 and <= short.MaxValue).ToList();
            int removed = (e.MapTiles.Count - maps.Count) + (e.Statics.Count - statics.Count);
            var current = e;
            if (removed > 0)
            {
                trimmed += removed;
                changedFiles.Add(e.File);
                log.AppendLine(Invariant, $"TRIMMED {removed} out-of-range tile ref(s) from {e.HashKey} in {e.File}");
                current = e with { MapTiles = maps, Statics = statics };
            }
            if (ids.Any(i => !terrainIds.Contains(i)))
            {
                unknownTerrain++;
                log.AppendLine(Invariant, $"REPORT-ONLY unknown terrain ID in key {e.HashKey} in {e.File} (kept; add the terrain to Terrain.xml or remove the rule yourself)");
            }
            kept.Add(current);
        }

        int written = 0;
        var outputDirectory = Path.Combine(outputFolder, CustomSubPath);
        var keptByFile = kept.ToLookup(k => k.File, StringComparer.OrdinalIgnoreCase);
        foreach (var file in changedFiles)
        {
            MapCreatorXml.WriteTransitionFile(Path.Combine(outputDirectory, file), keptByFile[file], commentFor);
            written++;
        }

        var fills = new List<TransEntry>();
        var fillsName = FreeFillsName(sources.Select(s => s.Relative));
        foreach (var line in fillLines.Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            if (!TryParseFill(line, terrainIds, out var fill, out var error))
            {
                log.AppendLine("FILL REJECTED '" + line + "': " + error);
                continue;
            }
            if (!seen.Add(fill!.HashKey))
            {
                log.AppendLine("FILL SKIPPED " + fill.HashKey + ": key already exists");
                continue;
            }
            fills.Add(fill with { File = fillsName });
        }
        if (fills.Count > 0)
        {
            MapCreatorXml.WriteTransitionFile(Path.Combine(outputDirectory, fillsName), fills, commentFor);
            written++;
        }

        var report = new StringBuilder();
        report.AppendLine(Invariant, $"Scanned {entries.Count} transition entries. Dropped {dropped}, trimmed {trimmed}, filled {fills.Count}, unknown-terrain reported {unknownTerrain}. Files written {written}.");
        if (fills.Count > 0)
            report.AppendLine("Fills written to " + fillsName + ".");
        report.AppendLine("Original files were not modified.");
        report.Append(log);

        var text = report.ToString();
        Directory.CreateDirectory(outputFolder);
        File.WriteAllText(Path.Combine(outputFolder, "REPORT.md"), "# Repair report\n\n" + text);
        File.WriteAllText(Path.Combine(outputFolder, "INSTALL.md"), InstallText(written));
        return new RepairResult(true, text, written, dropped, trimmed, fills.Count);

        static RepairResult Fail(string message) => new(false, message, 0, 0, 0, 0);
    }

    private static string FreeFillsName(IEnumerable<string> existing)
    {
        var taken = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = FillsFileName;
        for (int i = 2; taken.Contains(name); i++)
            name = string.Create(Invariant, $"RepairFills{i}.xml");
        return name;
    }

    private static string InstallText(int files) =>
        "# Install the repaired transition XML\n\n" +
        "Files written: " + files.ToString(Invariant) + "\n\n" +
        "1. Close MapCreator and Visual Studio.\n" +
        "2. Copy the folder `XMLFacetData\\Custom\\Transitions` from this output into your MapCreator source at\n" +
        "   `MapCreator.Engine\\Compiler\\XMLFacetData\\Custom\\Transitions` (merge; keep the sub-folder structure).\n" +
        "   Files with the same relative path as an original REPLACE that original at compile time.\n" +
        "3. No project edit needed: MapCreator.Engine.csproj already embeds everything under Compiler\\XMLFacetData\\**, including Custom.\n" +
        "4. Rebuild MapCreator.Engine, then run MapCreator.\n" +
        "5. Run find_missing_transitions on your Terrain.bmp to confirm.\n\n" +
        "Nothing in your original XMLFacetData was changed. Delete the copied files to undo.\n" +
        "See REPORT.md for exactly what was changed.\n";
}
