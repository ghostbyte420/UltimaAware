using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UltimaAware.Services;

/// <summary>
/// Lists what the code really expects from its input files: which data files it opens, which XML names
/// it looks for, what bitmap checks it makes, and the error messages that state a rule. Read-only.
/// </summary>
internal static class InputContract
{
    private const int MaxItemsPerFile = 30;
    private const int MaxRulesPerFile = 8;
    private const int MaxBitmapLinesPerFile = 6;
    private const int MinRuleLength = 8;
    private const int MaxRuleLength = 200;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly Regex XmlNameRx = SourceScan.NewRegex(
        @"(?:GetAttribute|GetAttributeValue|Attribute|Attributes|SelectNodes|SelectSingleNode|Element|Elements|Descendants|GetElementsByTagName)\s*[\(\[]\s*@?""([^""]+)""");

    private static readonly Regex XmlAttrRx = SourceScan.NewRegex(
        @"\[\s*Xml(?:Attribute|Element|Root|Array|ArrayItem)\s*\(\s*(?:\w+\s*:\s*)?""([^""]+)""");

    private static readonly Regex LiteralRx = SourceScan.NewRegex(@"""((?:[^""\\]|\\.)*)""");

    private static readonly Regex BitmapRx = SourceScan.NewRegex(@"Format8bppIndexed|PixelFormat\.|\s%\s*8\b");

    private static readonly string[] RuleWords =
        ["must", "required", "missing", "invalid", "not found", "cannot", "unknown", "duplicate"];

    private sealed record Row(string Rel, List<string> DataFiles, List<string> XmlNames,
        List<string> Rules, List<string> BitmapLines);

    public static string Run(string sourceFolder)
    {
        PathGuard.RequireFullyQualified(sourceFolder);
        if (!Directory.Exists(sourceFolder))
            return "FAILED: Folder not found: " + sourceFolder;
        return SourceScan.Guarded(() => Build(sourceFolder));
    }

    private static string Build(string sourceFolder)
    {
        var files = SourceScan.CsFiles(sourceFolder, includeDesigner: false);
        if (files.Files.Count == 0)
            return "FAILED: No C# files found under " + sourceFolder;

        var rows = files.Files.Select(f => ReadFile(sourceFolder, f))
            .Where(r => r.DataFiles.Count + r.XmlNames.Count + r.Rules.Count + r.BitmapLines.Count > 0)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine(Invariant, $"# What the code expects from your files ({sourceFolder})");
        sb.AppendLine(Invariant, $"C# files read: {files.Files.Count}. Files with something to report: {rows.Count}. Nothing was changed.");
        sb.AppendLine("This is what the CODE does, not what a guide says. If they disagree, trust this list.");
        sb.AppendLine("An XML name below is a tag or attribute the code looks for. If it is missing in your file, the code may skip it or fail.");
        SourceScan.AddSkipped(sb, files);
        sb.AppendLine();
        foreach (var r in rows)
            AddRow(sb, r);
        if (rows.Count == 0)
            sb.AppendLine("Nothing found.");
        return sb.ToString();
    }

    private static Row ReadFile(string root, string file)
    {
        var dataFiles = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var xmlNames = new SortedSet<string>(StringComparer.Ordinal);
        var rules = new List<string>();
        var bitmapLines = new List<string>();

        foreach (var (_, text) in SourceScan.CodeLines(file))
        {
            foreach (Match m in SourceScan.DataFileRx.Matches(text))
                dataFiles.Add(m.Groups[1].Value);
            foreach (Match m in XmlNameRx.Matches(text))
                xmlNames.Add(m.Groups[1].Value);
            foreach (Match m in XmlAttrRx.Matches(text))
                xmlNames.Add(m.Groups[1].Value);
            if (bitmapLines.Count < MaxBitmapLinesPerFile && BitmapRx.IsMatch(text))
                bitmapLines.Add(text.Trim());
            CollectRules(text, rules);
        }
        return new Row(Path.GetRelativePath(root, file), dataFiles.ToList(), xmlNames.ToList(), rules, bitmapLines);
    }

    private static void CollectRules(string codeLine, List<string> rules)
    {
        foreach (Match m in LiteralRx.Matches(codeLine))
        {
            if (rules.Count >= MaxRulesPerFile)
                return;
            string literal = m.Groups[1].Value;
            if (literal.Length < MinRuleLength || literal.Length > MaxRuleLength || !literal.Contains(' '))
                continue;
            if (RuleWords.Any(w => literal.Contains(w, StringComparison.OrdinalIgnoreCase)))
                rules.Add(literal);
        }
    }

    private static void AddRow(StringBuilder sb, Row r)
    {
        sb.AppendLine("## " + r.Rel);
        if (r.DataFiles.Count > 0)
            sb.AppendLine("Data files it names: " + string.Join(", ", r.DataFiles.Take(MaxItemsPerFile)));
        if (r.XmlNames.Count > 0)
            sb.AppendLine("XML names it looks for: " + string.Join(", ", r.XmlNames.Take(MaxItemsPerFile)));
        if (r.BitmapLines.Count > 0)
        {
            sb.AppendLine("Bitmap checks (size and color format):");
            foreach (var line in r.BitmapLines)
                sb.AppendLine("    " + line);
        }
        if (r.Rules.Count > 0)
        {
            sb.AppendLine("Rules stated in its messages:");
            foreach (var rule in r.Rules)
                sb.AppendLine("    \"" + rule + "\"");
        }
        sb.AppendLine();
    }
}
