using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UltimaAware.Services;

/// <summary>
/// Before a class or method is changed, shows where its name is used: where it is defined, every use grouped by
/// part of the program, and the files that depend on the types doing the using. It reads text, so it can
/// over-count if two things share a name. Read-only.
/// </summary>
internal static class CodeImpact
{
    private const int MaxFollowTypes = 25;
    private const int MaxResultsLimit = 1000;
    private const string NoOwner = "(outside any type)";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly Regex NameRx = SourceScan.NewRegex(@"^[A-Za-z_]\w*\z");

    private static readonly Regex TypeRx = SourceScan.NewRegex(
        @"\b(?:class|struct|enum|interface|record)\s+([A-Za-z_]\w*)");

    private static readonly Regex WordRx = SourceScan.NewRegex(@"[A-Za-z_]\w*");

    private sealed record Use(string Rel, int Line, string Owner, string Text, bool IsDefinition);

    public static string Run(string sourceFolder, string symbolName, int maxResults)
    {
        PathGuard.RequireFullyQualified(sourceFolder);
        if (!Directory.Exists(sourceFolder))
            return "FAILED: Folder not found: " + sourceFolder;
        if (!NameRx.IsMatch(symbolName ?? ""))
            return "FAILED: symbolName must be one class or method name, with no spaces or dots.";
        if (maxResults < 1 || maxResults > MaxResultsLimit)
            return "FAILED: maxResults must be from 1 to 1000.";
        return SourceScan.Guarded(() => Build(sourceFolder, symbolName!, maxResults));
    }

    private static string Build(string sourceFolder, string symbol, int maxResults)
    {
        var files = SourceScan.CsFiles(sourceFolder, includeDesigner: true);
        if (files.Files.Count == 0)
            return "FAILED: No C# files found under " + sourceFolder;

        string escaped = Regex.Escape(symbol);
        var useRx = SourceScan.NewRegex(@"\b" + escaped + @"\b");
        var typeDef = SourceScan.NewRegex(@"\b(?:class|struct|enum|interface|record)\s+" + escaped + @"\b");
        var methodDef = SourceScan.NewRegex(
            @"^\s*(?:(?:public|private|internal|protected|static|override|virtual|async)\s+)+[\w<>\[\],\.\?]+\s+" + escaped + @"\s*[\(\{;=]");

        var uses = new List<Use>();
        var wordsByFile = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.Files)
        {
            string rel = Path.GetRelativePath(sourceFolder, file);
            var words = new HashSet<string>(StringComparer.Ordinal);
            string owner = NoOwner;
            foreach (var (line, code) in SourceScan.CodeLines(file))
            {
                var typeMatch = TypeRx.Match(code);
                if (typeMatch.Success)
                    owner = typeMatch.Groups[1].Value;
                foreach (Match w in WordRx.Matches(code))
                    words.Add(w.Value);
                if (!useRx.IsMatch(code))
                    continue;
                bool isDefinition = typeDef.IsMatch(code) || methodDef.IsMatch(code);
                uses.Add(new Use(rel, line, owner, code.Trim(), isDefinition));
            }
            wordsByFile[rel] = words;
        }

        var sb = new StringBuilder();
        var definitions = uses.Where(u => u.IsDefinition).ToList();
        var others = uses.Where(u => !u.IsDefinition).ToList();
        sb.AppendLine(Invariant, $"# Impact of changing '{symbol}' in {sourceFolder}");
        sb.AppendLine(Invariant, $"Defined {definitions.Count} time(s). Used {others.Count} time(s) in {others.Select(u => u.Rel).Distinct().Count()} file(s). Nothing was changed.");
        sb.AppendLine("This tool reads text. If two different things share this name, both are counted. Check each line.");
        SourceScan.AddSkipped(sb, files);
        sb.AppendLine();
        AddUses(sb, definitions, others, maxResults);
        AddSecondStep(sb, symbol, others, wordsByFile);
        return sb.ToString();
    }

    private static void AddUses(StringBuilder sb, List<Use> definitions, List<Use> others, int maxResults)
    {
        sb.AppendLine("## Where it is defined");
        foreach (var d in definitions)
            sb.AppendLine(Invariant, $"- {d.Rel}:{d.Line}  {d.Text}");
        if (definitions.Count == 0)
            sb.AppendLine("No definition found in this folder. It may come from a library.");
        sb.AppendLine();

        sb.AppendLine("## Where it is used, by part of the program");
        foreach (var g in others.GroupBy(u => SourceScan.Area(u.Rel)).OrderByDescending(g => g.Count()))
            sb.AppendLine(Invariant, $"- {g.Key}: {g.Count()} use(s) in {g.Select(u => u.Rel).Distinct().Count()} file(s)");
        sb.AppendLine();

        sb.AppendLine("## Each use (file, line, code)");
        foreach (var u in others.Take(maxResults))
            sb.AppendLine(Invariant, $"- {u.Rel}:{u.Line}  in {u.Owner}: {SourceScan.Shorten(u.Text)}");
        if (others.Count > maxResults)
            sb.AppendLine(Invariant, $"(+{others.Count - maxResults} more. Raise maxResults to see them.)");
        sb.AppendLine();
    }

    private static void AddSecondStep(StringBuilder sb, string symbol, List<Use> others,
        Dictionary<string, HashSet<string>> wordsByFile)
    {
        sb.AppendLine("## One step further out");
        sb.AppendLine("These types use the name above. Other files that use these types could feel the change too.");
        var owners = others.Select(u => u.Owner).Where(o => o != symbol && o != NoOwner).Distinct()
            .OrderBy(o => o, StringComparer.Ordinal).Take(MaxFollowTypes).ToList();
        if (owners.Count == 0)
        {
            sb.AppendLine("None.");
            return;
        }
        foreach (var owner in owners)
        {
            int dependents = wordsByFile.Count(kv => kv.Value.Contains(owner));
            sb.AppendLine(Invariant, $"- {owner}: named in {dependents} file(s)");
        }
    }
}
