namespace UltimaAware.Services;

internal sealed record CreateResult(bool Ok, string Report, string FilePath);

/// <summary>
/// Creates one new transition rule in a new or empty output folder. Refuses a HashKey that already
/// exists, because the compiler would ignore the later copy. Never invents tile IDs.
/// </summary>
internal static class TransitionCreate
{
    public const string CustomSubPath = @"XMLFacetData\Custom\Transitions";

    public static CreateResult Create(string transitionsFolder, string terrainXmlPath, string outputFolder,
        string hashKey, string description, string mapTileIds, string? staticTileIds, string fileName,
        Func<int, string?>? commentFor)
    {
        if (!Directory.Exists(transitionsFolder))
            return Fail("Transitions folder not found: " + transitionsFolder);
        if (!File.Exists(terrainXmlPath))
            return Fail("Terrain.xml not found: " + terrainXmlPath);
        var folderProblem = MapCreatorXml.OutputFolderProblem(outputFolder);
        if (folderProblem is not null)
            return Fail(folderProblem);

        string name = (fileName ?? "").Trim();
        if (name.Length == 0)
            return Fail("fileName is required (e.g. 'My Rule.xml').");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return Fail("fileName must be a plain file name without folders or invalid characters.");
        if (MapCreatorXml.IsReservedFileName(name))
            return Fail("fileName is a reserved Windows name: " + name);
        if (!name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            name += ".xml";

        var key = (hashKey ?? "").Trim().ToUpperInvariant();
        if (!MapCreatorXml.TryParseKey(key, out var ids))
            return Fail("HashKey must be 18 hex characters (nine 2-hex terrain IDs).");
        if (string.IsNullOrWhiteSpace(description))
            return Fail("description is required.");

        var maps = MapCreatorXml.ParseTileList(mapTileIds ?? "", out var mapError);
        if (mapError is not null)
            return Fail(mapError);
        var statics = MapCreatorXml.ParseTileList(staticTileIds ?? "", out var staticError);
        if (staticError is not null)
            return Fail(staticError);
        if (maps.Count == 0)
            return Fail("No MapTile IDs given. Without them MapCreator falls back to the Terrain.xml TileID; supply the land tile IDs you want (this tool never guesses).");

        var terrainIds = MapCreatorXml.LoadTerrains(terrainXmlPath).Select(t => t.Id).ToHashSet();
        var entry = new TransEntry(name, description.Trim(), key, maps, statics, null);
        var errors = MapCreatorXml.Validate(entry, terrainIds);
        if (errors.Count > 0)
            return Fail(string.Join("\n", errors));

        var existing = MapCreatorXml.LoadTransitions(transitionsFolder).FirstOrDefault(
            t => string.Equals(t.HashKey, key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return Fail($"Key {key} already exists in '{existing.File}' (first duplicate wins, a new copy would be ignored). Nothing written.");

        string path = Path.Combine(outputFolder, CustomSubPath, name);
        MapCreatorXml.WriteTransitionFile(path, [entry], commentFor);
        File.WriteAllText(Path.Combine(outputFolder, "INSTALL.md"), InstallText(name));

        int distinct = ids.Distinct().Count();
        string kind = distinct <= 2 ? "2-way" : distinct == 3 ? "3-way" : $"{distinct}-way";
        return new CreateResult(true,
            $"Created {kind} rule {key} with {maps.Count} map tile(s) and {statics.Count} static(s). Wrote {path} and INSTALL.md. Originals untouched.", path);

        static CreateResult Fail(string message) => new(false, message, "");
    }

    private static string InstallText(string file) =>
        "# Install the new transition rule\n\n" +
        "1. Close MapCreator and Visual Studio.\n" +
        "2. Copy `XMLFacetData\\Custom\\Transitions\\" + file + "` from this output into your MapCreator source at\n" +
        "   `MapCreator.Engine\\Compiler\\XMLFacetData\\Custom\\Transitions\\` (keep the name; it is a NEW file).\n" +
        "3. No project edit needed: the csproj embeds everything under Compiler\\XMLFacetData\\**.\n" +
        "4. Rebuild MapCreator.Engine, run MapCreator, then run find_missing_transitions to confirm.\n\n" +
        "Nothing in your original XMLFacetData was changed. Delete the copied file to undo.\n";
}
