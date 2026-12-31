using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace UltimaAware.Services;

internal sealed record TerrainDef(string Name, int Id, int TileId, int R, int G, int B, int Base, bool Random);

internal sealed record TileRef(int TileId, int AltIdMod);

internal sealed record TransEntry(string File, string Description, string HashKey,
    List<TileRef> MapTiles, List<TileRef> Statics, string? RandomFile);

internal sealed record DuplicateKey(string HashKey, string WinnerFile, string LoserFile);

/// <summary>Reader, validator and writer for MapCreator Terrain.xml and transition XML.</summary>
internal static class MapCreatorXml
{
    public const int BlankGroupHardcodedTile = 254;
    public const int MaxLandTileId = 0x3FFF;
    public const long MaxXmlBytes = 16 * 1024 * 1024;
    public const int MaxXmlFiles = 5000;

    public static XDocument LoadDocument(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxXmlBytes)
            throw new InvalidDataException($"{path}: XML file is larger than 16 MB.");
        try
        {
            return XDocument.Load(stream);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }

    public static List<TerrainDef> LoadTerrains(string terrainXmlPath) => ReadTerrains(LoadDocument(terrainXmlPath));

    public static List<TerrainDef> ReadTerrains(XDocument document) =>
        document.Descendants("Terrain")
            .Select(e => new TerrainDef(
                (string?)e.Attribute("Name") ?? "",
                ParseInt(e, "ID"), ParseInt(e, "TileID"),
                ParseInt(e, "R"), ParseInt(e, "G"), ParseInt(e, "B"),
                ParseInt(e, "Base"),
                string.Equals((string?)e.Attribute("Random"), "true", StringComparison.OrdinalIgnoreCase)))
            .ToList();

    /// <summary>Every *.xml under a folder, ordered by relative path the way the compiler loads them.</summary>
    public static List<(string Full, string Relative)> ListXmlFiles(string folder)
    {
        var files = Directory.EnumerateFiles(folder, "*.xml", SearchOption.AllDirectories)
            .Take(MaxXmlFiles + 1)
            .Select(f => (Full: f, Relative: Path.GetRelativePath(folder, f)))
            .ToList();
        if (files.Count > MaxXmlFiles)
            throw new InvalidDataException($"{folder}: more than 5,000 XML files.");
        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Relative, b.Relative));
        return files;
    }

    public static List<TransEntry> LoadTransitions(string folder)
    {
        var all = new List<TransEntry>();
        foreach (var (full, relative) in ListXmlFiles(folder))
            all.AddRange(LoadTransitionFile(full, relative));
        return all;
    }

    public static List<TransEntry> LoadTransitionFile(string path, string? label = null) =>
        LoadDocument(path).Descendants("TransInfo")
            .Select(t => new TransEntry(label ?? path,
                (string?)t.Attribute("Description") ?? "",
                ((string?)t.Attribute("HashKey") ?? "").ToUpperInvariant(),
                ReadTiles(t.Element("MapTiles"), "MapTile"),
                ReadTiles(t.Element("StaticTiles"), "StaticTile"),
                (string?)t.Attribute("File")))
            .ToList();

    /// <summary>The compiler keeps the first key it loads; later duplicates are silently skipped.</summary>
    public static List<DuplicateKey> FindDuplicates(IEnumerable<TransEntry> orderedEntries)
    {
        var first = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<DuplicateKey>();
        foreach (var e in orderedEntries)
        {
            if (first.TryGetValue(e.HashKey, out var winner))
                duplicates.Add(new DuplicateKey(e.HashKey, winner, e.File));
            else
                first[e.HashKey] = e.File;
        }
        return duplicates;
    }

    public static bool TryParseKey(string key, out int[] ids)
    {
        ids = new int[9];
        if (key.Length != 18)
            return false;
        for (int i = 0; i < 9; i++)
        {
            if (!int.TryParse(key.AsSpan(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ids[i]))
                return false;
        }
        return true;
    }

    public static string BuildKey(IReadOnlyList<int> ids) =>
        string.Concat(ids.Select(i => i.ToString("X2", CultureInfo.InvariantCulture)));

    public static int DistinctTerrainCount(string key) =>
        TryParseKey(key, out var ids) ? ids.Distinct().Count() : 0;

    /// <summary>Problems that would break or silently weaken a compile. Empty means OK.</summary>
    public static List<string> Validate(TransEntry e, ISet<int> terrainIds)
    {
        var errors = new List<string>();
        if (!TryParseKey(e.HashKey, out var ids))
        {
            errors.Add($"HashKey '{e.HashKey}' must be 18 hex characters (nine 2-hex terrain IDs).");
        }
        else
        {
            foreach (var id in ids.Distinct().Where(i => !terrainIds.Contains(i)))
                errors.Add($"HashKey '{e.HashKey}' uses terrain ID {id} (0x{id:X2}) not in Terrain.xml.");
        }
        foreach (var m in e.MapTiles)
        {
            if (m.TileId is < 0 or > MaxLandTileId)
                errors.Add($"HashKey '{e.HashKey}': MapTile {m.TileId} outside land range 0-{MaxLandTileId}.");
        }
        foreach (var s in e.Statics)
        {
            if (s.TileId is < 0 or > short.MaxValue)
                errors.Add($"HashKey '{e.HashKey}': StaticTile {s.TileId} outside 0-{short.MaxValue}.");
        }
        return errors;
    }

    public static List<string> ValidateTerrains(IReadOnlyList<TerrainDef> terrains)
    {
        var errors = new List<string>();
        foreach (var g in terrains.GroupBy(t => t.Id).Where(g => g.Count() > 1))
            errors.Add($"Terrain ID {g.Key} used more than once: {string.Join(", ", g.Select(t => t.Name))}.");
        foreach (var g in terrains.GroupBy(t => (t.R, t.G, t.B)).Where(g => g.Count() > 1))
            errors.Add($"Colour {g.Key.R},{g.Key.G},{g.Key.B} shared by: {string.Join(", ", g.Select(t => t.Name))}.");
        foreach (var t in terrains)
        {
            if (t.Id is < 0 or > 255)
                errors.Add($"Terrain '{t.Name}' ID {t.Id} outside 0-255.");
            if (t.Id == BlankGroupHardcodedTile)
                errors.Add($"Terrain '{t.Name}' uses ID 254, which the compiler hardcodes to tile 1078.");
            if (t.R > 255 || t.G > 255 || t.B > 255 || t.Base > 255)
                errors.Add($"Terrain '{t.Name}' has a byte value above 255.");
        }
        return errors;
    }

    /// <summary>Writes a transition file in the compiler's format.</summary>
    public static void WriteTransitionFile(string path, IEnumerable<TransEntry> entries, Func<int, string?>? commentFor = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var settings = new XmlWriterSettings { Indent = true, IndentChars = "  ", Encoding = new UTF8Encoding(false) };
        using var w = XmlWriter.Create(path, settings);
        w.WriteStartDocument();
        w.WriteStartElement("Trans");
        foreach (var e in entries)
        {
            w.WriteStartElement("TransInfo");
            w.WriteAttributeString("Description", e.Description);
            w.WriteAttributeString("HashKey", e.HashKey);
            if (!string.IsNullOrEmpty(e.RandomFile))
                w.WriteAttributeString("File", e.RandomFile);
            w.WriteStartElement("MapTiles");
            foreach (var m in e.MapTiles)
            {
                var comment = commentFor?.Invoke(m.TileId);
                if (!string.IsNullOrEmpty(comment))
                    w.WriteComment(" " + comment.Replace("--", "- -", StringComparison.Ordinal) + " ");
                WriteTile(w, "MapTile", m);
            }
            w.WriteEndElement();
            w.WriteStartElement("StaticTiles");
            foreach (var s in e.Statics)
                WriteTile(w, "StaticTile", s);
            w.WriteEndElement();
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndDocument();
    }

    /// <summary>The compiler tries decimal first, then hex. Returns -1 when neither parses.</summary>
    public static int ParseTileId(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return -1;
        if (short.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d))
            return d;
        var hex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s;
        return int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var x) ? x : -1;
    }

    /// <summary>Parses a comma list of tile IDs. Sets error at the first bad value.</summary>
    public static List<TileRef> ParseTileList(string text, out string? error)
    {
        error = null;
        var list = new List<TileRef>();
        foreach (var s in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int v = ParseTileId(s);
            if (v < 0)
            {
                error = "bad tile ID '" + s + "'";
                return list;
            }
            list.Add(new TileRef(v, 0));
        }
        return list;
    }

    public static bool IsReservedFileName(string fileName)
    {
        var stem = fileName.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && stem[3] is >= '1' and <= '9'
                && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)));
    }

    /// <summary>Replaces characters that cannot appear in a file name, so XML terrain names stay inside the output folder.</summary>
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (cleaned.Length > 60)
            cleaned = cleaned[..60];
        if (cleaned.Length == 0)
            return "terrain";
        return IsReservedFileName(cleaned) ? "_" + cleaned : cleaned;
    }

    /// <summary>Null when the folder may be written to: it must not exist yet, or be an empty folder.</summary>
    public static string? OutputFolderProblem(string outputFolder)
    {
        if (File.Exists(outputFolder))
            return "Output folder is an existing file: " + outputFolder;
        if (Directory.Exists(outputFolder) && Directory.EnumerateFileSystemEntries(outputFolder).Any())
            return "Output folder is not empty; refusing to write: " + outputFolder;
        return null;
    }

    private static void WriteTile(XmlWriter w, string element, TileRef tile)
    {
        w.WriteStartElement(element);
        w.WriteAttributeString("TileID", tile.TileId.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("AltIDMod", tile.AltIdMod.ToString(CultureInfo.InvariantCulture));
        w.WriteEndElement();
    }

    private static List<TileRef> ReadTiles(XElement? parent, string name) =>
        parent is null
            ? []
            : parent.Elements(name)
                .Select(t => new TileRef(ParseTileId((string?)t.Attribute("TileID")), ParseInt(t, "AltIDMod")))
                .ToList();

    private static int ParseInt(XElement e, string attribute) =>
        int.TryParse((string?)e.Attribute(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
}
