using System.Globalization;

namespace UltimaAware.Services;

internal sealed record CommonEditResult(bool Ok, string Report, string FilePath);

/// <summary>
/// Edits the "uniform" rules in Common.xml (HashKey = one terrain ID repeated 9 times, the plain fill tiles).
/// Works on a copy written into a new/empty folder plus INSTALL.md. Never edits the original and never invents tile IDs.
/// </summary>
internal static class CommonEdit
{
    public const string CustomSubPath = @"XMLFacetData\Custom\Transitions";

    public static CommonEditResult Apply(string commonXmlPath, string terrainXmlPath, string outputFolder,
        int terrainId, string action, string mapTileIds, string? staticTileIds, string? description,
        Func<int, string?>? commentFor)
    {
        PathGuard.RequireFullyQualified(commonXmlPath);
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(outputFolder);
        if (!File.Exists(commonXmlPath))
            return Fail("Common.xml not found: " + commonXmlPath);
        if (!File.Exists(terrainXmlPath))
            return Fail("Terrain.xml not found: " + terrainXmlPath);
        var folderProblem = MapCreatorXml.OutputFolderProblem(outputFolder);
        if (folderProblem is not null)
            return Fail(folderProblem);
        if (terrainId < 0 || terrainId > 255)
            return Fail("terrainId must be 0-255.");
        string act = (action ?? "").Trim().ToUpperInvariant();
        if (act is not ("ADD" or "REPLACE" or "REMOVE"))
            return Fail("action must be add, replace or remove.");

        try
        {
            var terrains = MapCreatorXml.LoadTerrains(terrainXmlPath);
            var terrain = terrains.FirstOrDefault(t => t.Id == terrainId);
            if (terrain is null)
                return Fail(string.Create(CultureInfo.InvariantCulture,
                    $"Terrain ID {terrainId} (0x{terrainId:X2}) is not in Terrain.xml. Create it first with create_terrain_type."));

            string key = MapCreatorXml.BuildKey(Enumerable.Repeat(terrainId, 9).ToArray());
            var fileName = Path.GetFileName(commonXmlPath);
            var entries = MapCreatorXml.LoadTransitionFile(commonXmlPath, fileName);
            int index = entries.FindIndex(e => string.Equals(e.HashKey, key, StringComparison.OrdinalIgnoreCase));

            if (act == "REMOVE")
            {
                if (index < 0)
                    return Fail($"No uniform rule {key} in Common.xml; nothing to remove.");
                entries.RemoveAt(index);
            }
            else
            {
                if (act == "ADD" && index >= 0)
                    return Fail($"Uniform rule {key} already exists; use action=replace.");
                if (act == "REPLACE" && index < 0)
                    return Fail($"No uniform rule {key} to replace; use action=add.");
                var maps = MapCreatorXml.ParseTileList(mapTileIds ?? "", out var mapError);
                if (mapError is not null)
                    return Fail(mapError);
                var statics = MapCreatorXml.ParseTileList(staticTileIds ?? "", out var staticError);
                if (staticError is not null)
                    return Fail(staticError);
                if (maps.Count == 0)
                    return Fail("No MapTile IDs given (this tool never guesses tile IDs).");
                string text = string.IsNullOrWhiteSpace(description) ? "Common - " + terrain.Name : description.Trim();
                var entry = new TransEntry(fileName, text, key, maps, statics, null);
                var errors = MapCreatorXml.Validate(entry, terrains.Select(t => t.Id).ToHashSet());
                if (errors.Count > 0)
                    return Fail(string.Join("\n", errors));
                if (index >= 0)
                    entries[index] = entry;
                else
                    entries.Add(entry);
            }

            string path = Path.Combine(outputFolder, CustomSubPath, "Common.xml");
            MapCreatorXml.WriteTransitionFile(path, entries, commentFor);
            File.WriteAllText(Path.Combine(outputFolder, "INSTALL.md"),
                "# Install the edited Common.xml\n\n" +
                "1. Close MapCreator and Visual Studio.\n" +
                "2. Copy `XMLFacetData\\Custom\\Transitions\\Common.xml` into `MapCreator.Engine\\Compiler\\XMLFacetData\\Custom\\Transitions\\`.\n" +
                "   It has the same relative name as the original, so it replaces the original at compile time.\n" +
                "3. Rebuild MapCreator.Engine and run MapCreator.\n\n" +
                "The original Common.xml was not changed. Delete the copied file to undo.\n");
            string report = string.Create(CultureInfo.InvariantCulture,
                $"{act.ToLowerInvariant()} done for terrain {terrainId} '{terrain.Name}' (key {key}). Common.xml now has {entries.Count} rules. Wrote {path} and INSTALL.md. Original untouched.");
            return new CommonEditResult(true, report, path);
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return Fail(ex.Message);
        }
    }

    private static CommonEditResult Fail(string message) => new(false, message, "");
}
