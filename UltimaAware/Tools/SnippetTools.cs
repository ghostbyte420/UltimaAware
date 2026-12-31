using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Read-only C# snippet generator (ServUO/RunUO style Point3D list and Rectangle2D). Needs no map files.
/// </summary>
[McpServerToolType]
internal static class SnippetTools
{
    private const int MaxCoordinates = 500;
    private const int MaxTextLength = 100_000;
    private const int MaxNumber = 1_000_000;

    private static readonly Regex NumberPair = SourceScan.NewRegex(@"(-?\d+)\s*[, ]\s*(-?\d+)");
    private static readonly Regex NotIdentifier = SourceScan.NewRegex("[^A-Za-z0-9_]");
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Generates C# snippets (ServUO/RunUO style) from coordinates: a Point3D array and a Rectangle2D bounding box. Give either a coordinate list (one 'x,y' per line or separated by ';', max 500) or a rectangle (x, y, width, height). Numbers must be within +/-1,000,000. Read-only, uses no files.")]
    public static string GenerateCodeSnippet(
        [Description("Name used for the generated C# variables, e.g. 'Spawns'.")] string name = "Points",
        [Description("Coordinates, e.g. '1432,1696' on each line or separated by ';'. Leave empty when using a rectangle.")] string? coordinates = null,
        [Description("Z value for every Point3D (default 0).")] int z = 0,
        [Description("Rectangle start X (used when no coordinate list is given).")] int x = 0,
        [Description("Rectangle start Y.")] int y = 0,
        [Description("Rectangle width in tiles (0 = not used).")] int width = 0,
        [Description("Rectangle height in tiles (0 = not used).")] int height = 0)
    {
        if (name?.Length > MaxTextLength || coordinates?.Length > MaxTextLength)
            return "Text is too long; the maximum is 100,000 characters.";
        if (new[] { z, x, y, width, height }.Any(n => !InRange(n)))
            return "Numbers must be between -1,000,000 and 1,000,000.";

        return SourceScan.Guarded(() => Build(name ?? "", coordinates, z, x, y, width, height));
    }

    private static bool InRange(int value) => value >= -MaxNumber && value <= MaxNumber;

    private static string Build(string name, string? coordinates, int z, int x, int y, int width, int height)
    {
        string id = NotIdentifier.Replace(name, "");
        if (id.Length == 0 || char.IsDigit(id[0]))
            id = "Points";
        var sb = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(coordinates))
        {
            var points = new List<(int X, int Y)>();
            foreach (Match match in NumberPair.Matches(coordinates))
            {
                if (points.Count == MaxCoordinates)
                    return "Too many coordinates; the maximum is 500.";
                if (!TryNumber(match.Groups[1].Value, out int px) || !TryNumber(match.Groups[2].Value, out int py))
                    return "Numbers must be between -1,000,000 and 1,000,000.";
                points.Add((px, py));
            }
            if (points.Count == 0)
                return "No 'x,y' pairs found in the text.";

            sb.AppendLine(Invariant, $"private static readonly Point3D[] {id} = new Point3D[]");
            sb.AppendLine("{");
            foreach (var (px, py) in points)
                sb.AppendLine(Invariant, $"    new Point3D({px}, {py}, {z}),");
            sb.AppendLine("};");
            int minX = points.Min(p => p.X), minY = points.Min(p => p.Y);
            int maxX = points.Max(p => p.X), maxY = points.Max(p => p.Y);
            sb.AppendLine();
            sb.AppendLine(Invariant,
                $"private static readonly Rectangle2D {id}Bounds = new Rectangle2D({minX}, {minY}, {maxX - minX + 1}, {maxY - minY + 1});");
            return sb.ToString();
        }

        if (width > 0 && height > 0)
        {
            sb.AppendLine(Invariant,
                $"private static readonly Rectangle2D {id}Bounds = new Rectangle2D({x}, {y}, {width}, {height});");
            sb.AppendLine();
            sb.AppendLine(Invariant,
                $"private static readonly Point3D {id}Center = new Point3D({x + width / 2}, {y + height / 2}, {z});");
            return sb.ToString();
        }

        return "Give either a coordinate list or a rectangle (width and height greater than 0).";
    }

    private static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, Invariant, out value) && InRange(value);
}
