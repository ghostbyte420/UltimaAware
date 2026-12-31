using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Finds 3x3 terrain patterns in Terrain.bmp that have no transition rule.</summary>
[McpServerToolType]
internal static class MissingTransitionTools
{
    private const string Hex = "0123456789ABCDEF";
    private const int MaxListed = 1000;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Finds 3x3 terrain patterns in a MapCreator Terrain.bmp (8-bit indexed) that have NO matching HashKey in the Transitions XML folder, so MapCreator would silently use the plain terrain tile there. All-same-group patterns are ignored. Edges wrap like MapCreator. Read-only; lists each missing key with cell count and first coordinate.")]
    public static string FindMissingTransitions(
        [Description("Full path to Terrain.bmp (8-bit indexed).")] string terrainBmpPath,
        [Description("Full path to the Transitions folder (searched recursively for *.xml).")] string transitionsFolderPath,
        [Description("Max missing keys to list, most frequent first, 1-1000. Default 30.")] int maxResults = 30,
        [Description("Comma list of terrain group IDs (decimal) treated as the official UO black 'Blank' side; a 3x3 pattern made only of these IDs plus at most one other group is skipped. Default '19'. Pass empty to report everything.")] string ignoreGroupIds = "19")
    {
        PathGuard.RequireFullyQualified(terrainBmpPath);
        PathGuard.RequireFullyQualified(transitionsFolderPath);
        if (maxResults is < 1 or > MaxListed)
            return "maxResults must be from 1 to 1000.";

        var ignored = new bool[256];
        foreach (var part in (ignoreGroupIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, Invariant, out int gid) || gid < 0 || gid > 255)
                return "Bad ignoreGroupIds value: " + part;
            ignored[gid] = true;
        }
        if (!File.Exists(terrainBmpPath))
            return "Terrain.bmp not found: " + terrainBmpPath;
        if (!Directory.Exists(transitionsFolderPath))
            return "Transitions folder not found: " + transitionsFolderPath;
        if (!BmpIndexReader.TryRead(terrainBmpPath, out var pixels, out int w, out int h, out var error))
            return "Cannot read Terrain.bmp: " + error;

        var rules = new HashSet<string>(StringComparer.Ordinal);
        int files = 0;
        var unreadable = new List<string>();
        try
        {
            foreach (var (full, relative) in MapCreatorXml.ListXmlFiles(transitionsFolderPath))
            {
                files++;
                try
                {
                    foreach (var e in MapCreatorXml.LoadDocument(full).Descendants("TransInfo"))
                        rules.Add(((string?)e.Attribute("HashKey") ?? "").Trim().ToUpperInvariant());
                }
                catch (Exception ex) when (MapSource.IsReadError(ex))
                {
                    unreadable.Add(relative);
                }
            }
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Cannot read the Transitions folder: " + ex.Message;
        }

        var missing = new Dictionary<string, (long Count, int X, int Y)>(StringComparer.Ordinal);
        long nonUniform = 0, skippedIgnored = 0;
        var cells = new byte[9];
        var chars = new char[18];
        for (int y = 0; y < h; y++)
        {
            int up = y == 0 ? h - 1 : y - 1, down = y == h - 1 ? 0 : y + 1;
            for (int x = 0; x < w; x++)
            {
                int left = x == 0 ? w - 1 : x - 1, right = x == w - 1 ? 0 : x + 1;
                cells[0] = pixels[up * w + left]; cells[1] = pixels[up * w + x]; cells[2] = pixels[up * w + right];
                cells[3] = pixels[y * w + left]; cells[4] = pixels[y * w + x]; cells[5] = pixels[y * w + right];
                cells[6] = pixels[down * w + left]; cells[7] = pixels[down * w + x]; cells[8] = pixels[down * w + right];
                if (cells.AsSpan().IndexOfAnyExcept(cells[0]) < 0)
                    continue;
                nonUniform++;

                int otherGroups = 0, firstOther = -1;
                bool hasIgnored = false;
                for (int k = 0; k < 9; k++)
                {
                    if (ignored[cells[k]])
                    {
                        hasIgnored = true;
                        continue;
                    }
                    if (firstOther < 0)
                    {
                        firstOther = cells[k];
                        otherGroups = 1;
                    }
                    else if (cells[k] != firstOther)
                    {
                        otherGroups = 2;
                    }
                }
                if (hasIgnored && otherGroups <= 1)
                {
                    skippedIgnored++;
                    continue;
                }

                for (int k = 0; k < 9; k++)
                {
                    chars[k * 2] = Hex[cells[k] >> 4];
                    chars[k * 2 + 1] = Hex[cells[k] & 15];
                }
                var key = new string(chars);
                if (rules.Contains(key))
                    continue;
                missing[key] = missing.TryGetValue(key, out var m) ? (m.Count + 1, m.X, m.Y) : (1, x, y);
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine(Invariant, $"Terrain.bmp {w}x{h}; {files} XML files ({unreadable.Count} unreadable), {rules.Count} distinct HashKeys.");
        foreach (var name in unreadable.Take(20))
            sb.AppendLine("Unreadable: " + name);
        sb.AppendLine(Invariant, $"Non-uniform 3x3 cells: {nonUniform:N0} ({skippedIgnored:N0} skipped as ignored Blank edges); distinct missing patterns: {missing.Count:N0}; cells hit: {missing.Values.Sum(v => v.Count):N0}.");
        foreach (var kv in missing.OrderByDescending(k => k.Value.Count).ThenBy(k => k.Key, StringComparer.Ordinal).Take(maxResults))
        {
            var k = kv.Key;
            sb.AppendLine(Invariant, $"{k}  x{kv.Value.Count:N0}  first at ({kv.Value.X},{kv.Value.Y})  grid: {k[..6]} / {k[6..12]} / {k[12..]}");
        }
        if (missing.Count == 0)
            sb.AppendLine("No missing transitions.");
        return sb.ToString();
    }
}
