using System.Globalization;
using System.Security;
using System.Text;

namespace UltimaAware.Services;

/// <summary>Writes a fill-in-the-blanks transition XML where every tile is a comment saying which way it faces.</summary>
internal static class TransitionTemplate
{
    // Cell order in a HashKey: NW,N,NE,W,C,E,SW,S,SE.
    internal static readonly (string Name, string Where, int[] Cells)[] Shapes =
    [
        ("Edge North", "the OTHER terrain is along the TOP (north) edge", [0, 1, 2]),
        ("Edge South", "the OTHER terrain is along the BOTTOM (south) edge", [6, 7, 8]),
        ("Edge West", "the OTHER terrain is along the LEFT (west) edge", [0, 3, 6]),
        ("Edge East", "the OTHER terrain is along the RIGHT (east) edge", [2, 5, 8]),
        ("Corner NW", "the OTHER terrain touches only the TOP-LEFT (north-west) corner", [0]),
        ("Corner NE", "the OTHER terrain touches only the TOP-RIGHT (north-east) corner", [2]),
        ("Corner SW", "the OTHER terrain touches only the BOTTOM-LEFT (south-west) corner", [6]),
        ("Corner SE", "the OTHER terrain touches only the BOTTOM-RIGHT (south-east) corner", [8]),
        ("Big Corner NW", "the OTHER terrain wraps the TOP and LEFT sides (north-west)", [0, 1, 2, 3, 6]),
        ("Big Corner NE", "the OTHER terrain wraps the TOP and RIGHT sides (north-east)", [0, 1, 2, 5, 8]),
        ("Big Corner SW", "the OTHER terrain wraps the BOTTOM and LEFT sides (south-west)", [0, 3, 6, 7, 8]),
        ("Big Corner SE", "the OTHER terrain wraps the BOTTOM and RIGHT sides (south-east)", [2, 5, 6, 7, 8]),
    ];

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static Dictionary<int, string> LoadTerrainNames(string terrainXmlPath)
    {
        var names = new Dictionary<int, string>();
        foreach (var e in MapCreatorXml.LoadDocument(terrainXmlPath).Descendants("Terrain"))
        {
            if (int.TryParse((string?)e.Attribute("ID"), NumberStyles.Integer, Invariant, out var id))
                names[id] = (string?)e.Attribute("Name") ?? "?";
        }
        return names;
    }

    /// <summary>Makes text safe inside an XML comment, which may not contain two hyphens in a row.</summary>
    public static string CommentSafe(string text)
    {
        while (text.Contains("--", StringComparison.Ordinal))
            text = text.Replace("--", "- -", StringComparison.Ordinal);
        return text;
    }

    public static string AttributeSafe(string text) => SecurityElement.Escape(text) ?? "";

    public static string Run(string terrainXmlPath, int centerTerrainId, int otherTerrainId, string outputFolderPath)
    {
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(outputFolderPath);
        if (!File.Exists(terrainXmlPath))
            return "Terrain.xml not found: " + terrainXmlPath;
        var folderProblem = MapCreatorXml.OutputFolderProblem(outputFolderPath);
        if (folderProblem is not null)
            return folderProblem;

        try
        {
            var names = LoadTerrainNames(terrainXmlPath);
            if (!names.TryGetValue(centerTerrainId, out var a))
                return $"Terrain ID {centerTerrainId} is not in Terrain.xml.";
            if (!names.TryGetValue(otherTerrainId, out var b))
                return $"Terrain ID {otherTerrainId} is not in Terrain.xml.";

            var folder = Path.Combine(outputFolderPath, "XMLFacetData", "Custom", "Transitions");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"{MapCreatorXml.SafeFileName(a)} to {MapCreatorXml.SafeFileName(b)} TEMPLATE.xml");
            File.WriteAllText(file, BuildXml(a, centerTerrainId, b, otherTerrainId), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(outputFolderPath, "INSTALL.md"),
                "# Template only\nThis file is NOT ready to use. Fill in every REPLACE_ME with a real tile ID, then validate the XML before copying it into MapCreator.\n");
            return $"Wrote template with {Shapes.Length} rules:\n{file}\nFill in each REPLACE_ME using the comments, then validate it. Originals were not touched.";
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Template not written: " + ex.Message;
        }
    }

    private static string BuildXml(string a, int centerId, string b, int otherId)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<!--");
        sb.AppendLine(Invariant, $"  TEMPLATE: {CommentSafe(a)} (ID {centerId}) in the middle, {CommentSafe(b)} (ID {otherId}) around it.");
        sb.AppendLine("  HOW TO USE: replace every TileID=\"REPLACE_ME\" with a real tile ID (a number).");
        sb.AppendLine("  Each comment tells you which way that tile must face. Delete a rule you do not need.");
        sb.AppendLine("  The 3x3 key reads left to right, top to bottom: NW N NE / W C E / SW S SE.");
        sb.AppendLine("-->");
        sb.AppendLine("<Trans>");
        foreach (var (name, where, cells) in Shapes)
        {
            var key = MapCreatorXml.BuildKey(Enumerable.Range(0, 9).Select(i => cells.Contains(i) ? otherId : centerId).ToList());
            sb.AppendLine(Invariant, $"  <!-- {name}: {where}. -->");
            sb.AppendLine(Invariant, $"  <TransInfo Description=\"{AttributeSafe(a)} To {AttributeSafe(b)} - {name}\" HashKey=\"{key}\">");
            sb.AppendLine("    <MapTiles>");
            sb.AppendLine(Invariant, $"      <!-- LAND TILE HERE: art for \"{name}\" ({where}) -->");
            sb.AppendLine("      <MapTile TileID=\"REPLACE_ME\" AltIDMod=\"0\" />");
            sb.AppendLine("    </MapTiles>");
            sb.AppendLine("    <StaticTiles>");
            sb.AppendLine(Invariant, $"      <!-- STATIC TILE HERE (optional): a static on the \"{name}\" side. Delete this line if none. -->");
            sb.AppendLine("      <StaticTile TileID=\"REPLACE_ME\" />");
            sb.AppendLine("    </StaticTiles>");
            sb.AppendLine("  </TransInfo>");
        }
        sb.AppendLine("</Trans>");
        return sb.ToString();
    }
}
