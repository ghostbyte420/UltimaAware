using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UltimaAware.Services;

internal sealed record SourceFiles(List<string> Files, int SkippedFolders);

/// <summary>
/// Shared reader for the C# source tools. It finds .cs files (skipping build and test-evidence folders)
/// and returns each line with the comments removed. Nothing here writes to disk.
/// </summary>
internal static class SourceScan
{
    public const int MaxFiles = 5000;
    public const long MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxFolderDepth = 25;
    private const int ShortTextLength = 110;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    private static readonly string[] SkippedNames =
        ["bin", "obj", ".git", ".vs", "node_modules", "packages", "evidence", "TestResults"];

    /// <summary>Matches a quoted text that looks like a data file name, such as "Terrain.xml".</summary>
    public static readonly Regex DataFileRx = NewRegex(
        @"""([^""\\]*\.(?:xml|bmp|mul|uop|csv|json|txt|idx|bin|def|png|log))""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Regex NewRegex(string pattern, RegexOptions options = RegexOptions.None) =>
        new(pattern, options | RegexOptions.Compiled, RegexTimeout);

    /// <summary>Runs a source tool, turning read, limit and regex-timeout errors into a FAILED report.</summary>
    public static string Guarded(Func<string> run)
    {
        try
        {
            return run();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex) || ex is RegexMatchTimeoutException)
        {
            return "FAILED: " + ex.Message;
        }
    }

    public static SourceFiles CsFiles(string root, bool includeDesigner)
    {
        var found = new List<string>();
        int skipped = 0;
        var pending = new Stack<(string Folder, int Depth)>();
        pending.Push((root, 0));
        while (pending.Count > 0)
        {
            var (folder, depth) = pending.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.cs"))
                {
                    if (!includeDesigner && file.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (found.Count == MaxFiles)
                        throw new InvalidDataException($"{root}: more than 5,000 C# files. Point at a smaller folder.");
                    found.Add(file);
                }

                if (depth == MaxFolderDepth)
                    continue;
                foreach (var sub in Directory.EnumerateDirectories(folder))
                {
                    if (SkippedNames.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase))
                        continue;
                    if (new DirectoryInfo(sub).LinkTarget is not null)
                        continue;
                    pending.Push((sub, depth + 1));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException)
            {
                skipped++;
            }
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return new SourceFiles(found, skipped);
    }

    public static void AddSkipped(StringBuilder sb, SourceFiles files)
    {
        if (files.SkippedFolders > 0)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"Folders that could not be opened and were skipped: {files.SkippedFolders}.");
    }

    /// <summary>The part of the program a file lives in: its first two folder names, e.g. "MapCreator.Engine\Compiler".</summary>
    public static string Area(string relativePath)
    {
        var parts = relativePath.Split('\\', '/');
        if (parts.Length <= 1)
            return "(top folder)";
        return parts.Length == 2 ? parts[0] : parts[0] + "\\" + parts[1];
    }

    public static string Shorten(string text) =>
        text.Length <= ShortTextLength ? text : text[..ShortTextLength] + "...";

    /// <summary>Returns every line of the file with comments removed. Text inside quotes is kept as is.</summary>
    public static List<(int Line, string Code)> CodeLines(string path)
    {
        if (new FileInfo(path).Length > MaxFileBytes)
            throw new InvalidDataException($"{path}: C# file is larger than 4 MB.");
        string text = File.ReadAllText(path);
        var lines = new List<(int, string)>();
        var sb = new StringBuilder();
        int line = 1;
        bool inBlock = false, inString = false, inVerbatim = false, inChar = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            char next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (c == '\r')
                continue;
            if (c == '\n')
            {
                lines.Add((line, sb.ToString()));
                sb.Clear();
                line++;
                if (!inVerbatim)
                    inString = false;
                inChar = false;
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/')
                {
                    inBlock = false;
                    i++;
                }
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (inVerbatim)
                {
                    if (c == '"')
                    {
                        if (next == '"')
                        {
                            sb.Append(next);
                            i++;
                        }
                        else
                        {
                            inString = false;
                            inVerbatim = false;
                        }
                    }
                }
                else if (c == '\\' && next != '\0' && next != '\n')
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && next != '\0' && next != '\n')
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '\'')
                {
                    inChar = false;
                }
                continue;
            }
            if (c == '/' && next == '/')
            {
                while (i + 1 < text.Length && text[i + 1] != '\n')
                    i++;
                continue;
            }
            if (c == '/' && next == '*')
            {
                inBlock = true;
                i++;
                continue;
            }
            if (c == '@' && next == '"')
            {
                inString = true;
                inVerbatim = true;
                sb.Append(c).Append(next);
                i++;
                continue;
            }
            if (c == '"')
                inString = true;
            else if (c == '\'')
                inChar = true;
            sb.Append(c);
        }
        lines.Add((line, sb.ToString()));
        return lines;
    }
}
