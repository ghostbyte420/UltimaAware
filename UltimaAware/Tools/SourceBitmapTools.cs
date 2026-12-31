using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Xml;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Read-only checks of MapCreator source bitmaps (Terrain.bmp / Altitude.bmp).</summary>
[McpServerToolType]
internal static class SourceBitmapTools
{
    private const int MaxResultsLimit = 256;

    [McpServerTool]
    [Description("Checks a MapCreator Terrain.bmp (and optionally Altitude.bmp): 8-bit indexed, width/height divisible by 8, same size as Altitude.bmp, and every Terrain.bmp palette index exists as a GroupID in Terrain.xml. Read-only; lists unknown indices with pixel counts and first coordinate.")]
    public static string CheckSourceBitmaps(
        [Description("Full path to Terrain.bmp (8-bit indexed).")] string terrainBmpPath,
        [Description("Full path to MapCreator's Terrain.xml.")] string terrainXmlPath,
        [Description("Optional full path to Altitude.bmp (8-bit indexed); must match Terrain.bmp size.")] string? altitudeBmpPath = null,
        [Description("Max unknown indices to list, 1-256 (default 20).")] int maxResults = 20)
    {
        PathGuard.RequireFullyQualified(terrainBmpPath);
        PathGuard.RequireFullyQualified(terrainXmlPath);
        bool hasAltitude = !string.IsNullOrWhiteSpace(altitudeBmpPath);
        if (hasAltitude)
            PathGuard.RequireFullyQualified(altitudeBmpPath!);
        if (!File.Exists(terrainBmpPath))
            return "Terrain.bmp not found: " + terrainBmpPath;
        if (!File.Exists(terrainXmlPath))
            return "Terrain.xml not found: " + terrainXmlPath;
        if (maxResults < 1 || maxResults > MaxResultsLimit)
            return "maxResults must be between 1 and 256.";

        var known = new bool[256];
        try
        {
            foreach (var terrain in MapCreatorXml.LoadDocument(terrainXmlPath).Descendants("Terrain"))
            {
                if (int.TryParse((string?)terrain.Attribute("ID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                    && id is >= 0 and <= 255)
                    known[id] = true;
            }
        }
        catch (InvalidDataException ex) when (ex.InnerException is XmlException)
        {
            return "Terrain.xml is not valid XML: " + ex.Message;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Check failed: " + ex.Message;
        }

        if (!BmpIndexReader.TryRead(terrainBmpPath, out var indices, out int w, out int h, out string error))
            return "Terrain.bmp problem: " + error;

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Terrain.bmp {w}x{h}.");
        if (w % 8 != 0 || h % 8 != 0)
            sb.AppendLine("PROBLEM: width and height must be divisible by 8 (map blocks are 8x8).");

        if (hasAltitude)
            CheckAltitude(sb, altitudeBmpPath!, w, h);

        var count = new long[256];
        var first = new int[256];
        Array.Fill(first, -1);
        for (int i = 0; i < indices.Length; i++)
        {
            byte v = indices[i];
            count[v]++;
            if (first[v] < 0)
                first[v] = i;
        }

        var unknown = Enumerable.Range(0, 256).Where(v => count[v] > 0 && !known[v])
            .OrderByDescending(v => count[v]).ToList();
        if (unknown.Count == 0)
        {
            sb.AppendLine("All Terrain.bmp palette indices exist in Terrain.xml.");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"PROBLEM: {unknown.Count} palette index(es) used in Terrain.bmp are NOT in Terrain.xml:");
            foreach (int v in unknown.Take(maxResults))
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"  index {v}  x{count[v]}  first at ({first[v] % w},{first[v] / w})");
        }
        return sb.ToString();
    }

    private static void CheckAltitude(StringBuilder sb, string path, int width, int height)
    {
        if (!File.Exists(path))
            sb.AppendLine("PROBLEM: Altitude.bmp not found: " + path);
        else if (!BmpIndexReader.TryRead(path, out _, out int aw, out int ah, out string error))
            sb.AppendLine("PROBLEM: Altitude.bmp: " + error);
        else if (aw != width || ah != height)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"PROBLEM: Altitude.bmp is {aw}x{ah} but Terrain.bmp is {width}x{height}; sizes must match.");
        else
            sb.AppendLine(CultureInfo.InvariantCulture, $"Altitude.bmp {aw}x{ah}: size matches.");
    }
}
