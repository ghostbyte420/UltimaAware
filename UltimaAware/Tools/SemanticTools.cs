using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Localized strings, speech keywords, radar colors, multis, verdata patches and ASCII fonts.</summary>
[McpServerToolType]
internal static class SemanticTools
{
    private const int MaxClilocMatches = 500;
    private const int MaxSpeechMatches = 500;
    private const int MaxComponents = 5000;
    private const int MaxVerdataPage = 1000;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Gets one localized string from a Cliloc.* file by its cliloc number.")]
    public static string GetLocalizedString(
        [Description("Full path to the cliloc file, for example Cliloc.enu.")] string clilocFilePath,
        [Description("The cliloc number to look up.")] int number)
    {
        PathGuard.RequireFullyQualified(clilocFilePath);

        if (!File.Exists(clilocFilePath))
            return "File not found: " + clilocFilePath;

        try
        {
            var entry = ClilocReader.GetByNumber(clilocFilePath, number);
            return entry is null
                ? string.Create(Invariant, $"No cliloc entry found for number {number}.")
                : string.Create(Invariant, $"Cliloc {entry.Number}: \"{entry.Text}\"");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to read cliloc {number}: {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Searches a Cliloc.* file for entries whose text contains the search text, ignoring case.")]
    public static string SearchLocalizedStrings(
        [Description("Full path to the cliloc file, for example Cliloc.enu.")] string clilocFilePath,
        [Description("Text to search for.")] string searchText,
        [Description("How many matches to skip.")] int offset = 0,
        [Description("Maximum number of matches to return, 1-500.")] int limit = 25)
    {
        PathGuard.RequireFullyQualified(clilocFilePath);

        if (!File.Exists(clilocFilePath))
            return "File not found: " + clilocFilePath;
        if (string.IsNullOrEmpty(searchText))
            return "searchText must not be empty.";
        if (offset < 0)
            return "offset must be 0 or greater.";
        if (limit is < 1 or > MaxClilocMatches)
            return "limit must be from 1 to 500.";

        try
        {
            var matches = ClilocReader.Search(clilocFilePath, searchText, offset, limit);
            if (matches.Count == 0)
                return $"No cliloc entries found matching '{searchText}'.";

            var sb = new StringBuilder();
            foreach (var entry in matches)
                sb.AppendLine(Invariant, $"{entry.Number}: \"{entry.Text}\"");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to search cliloc for '{searchText}': {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Searches speech.mul for speech command keywords that contain the search text, ignoring case.")]
    public static string SearchSpeech(
        [Description("Full path to speech.mul.")] string speechMulFilePath,
        [Description("Text to search for.")] string searchText)
    {
        PathGuard.RequireFullyQualified(speechMulFilePath);

        if (!File.Exists(speechMulFilePath))
            return "File not found: " + speechMulFilePath;
        if (string.IsNullOrEmpty(searchText))
            return "searchText must not be empty.";

        try
        {
            var matches = SpeechReader.Search(speechMulFilePath, searchText);
            if (matches.Count == 0)
                return $"No speech keywords found matching '{searchText}'.";

            var sb = new StringBuilder();
            foreach (var entry in matches.Take(MaxSpeechMatches))
                sb.AppendLine(Invariant, $"{entry.Id}: \"{entry.Keyword}\"");

            if (matches.Count > MaxSpeechMatches)
                sb.AppendLine(Invariant, $"{matches.Count - MaxSpeechMatches} more match(es) not shown; use a longer search text.");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return $"Failed to search speech.mul for '{searchText}': {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Gets the RGB color at an index of radarcol.mul, used by the radar map.")]
    public static string GetRadarColor(
        [Description("Full path to radarcol.mul.")] string radarColFilePath,
        [Description("Index into the radar color table.")] int index)
    {
        PathGuard.RequireFullyQualified(radarColFilePath);

        if (!File.Exists(radarColFilePath))
            return "File not found: " + radarColFilePath;

        try
        {
            long count = RadarColorReader.GetCount(radarColFilePath);
            if (count == 0)
                return "radarcol.mul holds no colors.";
            if (index < 0 || index >= count)
                return string.Create(Invariant, $"Index must be between 0 and {count - 1}.");

            var (r, g, b) = RadarColorReader.GetColor(radarColFilePath, index);
            return string.Create(Invariant, $"Radar color [{index}]: #{r:X2}{g:X2}{b:X2}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to read radar color {index}: {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Gets the component tiles of a multi (house or boat) from multi.idx and multi.mul.")]
    public static string GetMulti(
        [Description("Full path to multi.idx.")] string multiIdxFilePath,
        [Description("Full path to multi.mul.")] string multiMulFilePath,
        [Description("The multi ID to look up.")] int multiId)
    {
        PathGuard.RequireFullyQualified(multiIdxFilePath);
        PathGuard.RequireFullyQualified(multiMulFilePath);

        if (!File.Exists(multiIdxFilePath))
            return "File not found: " + multiIdxFilePath;
        if (!File.Exists(multiMulFilePath))
            return "File not found: " + multiMulFilePath;
        if (multiId < 0)
            return "multiId must be 0 or greater.";

        try
        {
            var detail = MultiReader.GetMulti(multiIdxFilePath, multiMulFilePath, multiId);
            if (detail is null)
                return string.Create(Invariant, $"No multi found for ID {multiId}.");

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Multi {detail.MultiId}: {detail.Components.Count} components");
            foreach (var c in detail.Components.Take(MaxComponents))
                sb.AppendLine(Invariant, $"  ItemId=0x{c.ItemId:X4} X={c.X} Y={c.Y} Z={c.Z} Visible={c.Visible}");

            if (detail.Components.Count > MaxComponents)
                sb.AppendLine(Invariant, $"{detail.Components.Count - MaxComponents} more component(s) not listed.");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to read multi {multiId}: {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Lists patch records of verdata.mul, the optional legacy file that overrides records of other .mul files.")]
    public static string ListVerdataPatches(
        [Description("Full path to verdata.mul.")] string verdataMulFilePath,
        [Description("Zero-based patch offset to start from.")] int offset = 0,
        [Description("Maximum number of patches to return, 1-1000.")] int limit = 100)
    {
        PathGuard.RequireFullyQualified(verdataMulFilePath);

        if (!File.Exists(verdataMulFilePath))
            return "File not found: " + verdataMulFilePath;
        if (offset < 0)
            return "offset must be 0 or greater.";
        if (limit is < 1 or > MaxVerdataPage)
            return "limit must be from 1 to 1000.";

        try
        {
            var page = VerdataReader.ReadPage(verdataMulFilePath, offset, limit);
            if (page.Total == 0)
                return "verdata.mul contains no patches.";

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"{page.Total} total patch(es); showing {page.Patches.Count} starting at offset {offset}:");
            foreach (var p in page.Patches)
            {
                sb.AppendLine(
                    Invariant,
                    $"  [{p.Index}] file={VerdataReader.GetFileName(p.FileId)} (id={p.FileId}) index={p.FileIndex} lookup={p.Lookup} length={p.Length} extra={p.Extra}");
            }

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Failed to read verdata patches: " + ex.Message;
        }
    }

    [McpServerTool]
    [Description("Lists the ASCII fonts of fonts.mul with their height and number of glyphs.")]
    public static string ListAsciiFonts(
        [Description("Full path to fonts.mul.")] string fontsMulFilePath)
    {
        PathGuard.RequireFullyQualified(fontsMulFilePath);

        if (!File.Exists(fontsMulFilePath))
            return "File not found: " + fontsMulFilePath;

        try
        {
            var fonts = AsciiFontReader.ReadAll(fontsMulFilePath);
            if (fonts.Count == 0)
                return "No fonts found.";

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"{fonts.Count} ASCII font(s):");
            foreach (var font in fonts)
            {
                int glyphCount = font.Glyphs.Count(glyph => glyph is not null);
                sb.AppendLine(Invariant, $"  Font {font.FontId}: height={font.Height}, {glyphCount} defined glyph(s)");
            }

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Failed to list ASCII fonts: " + ex.Message;
        }
    }

    [McpServerTool]
    [Description("Renders a line of text with an ASCII font from fonts.mul to a PNG file and returns the saved path.")]
    public static string RenderAsciiText(
        [Description("Full path to fonts.mul.")] string fontsMulFilePath,
        [Description("ASCII font index, 0-9.")] int fontId,
        [Description("Text to render, up to 500 characters.")] string text,
        [Description("Full path, or a file name without folders, ending in .png. Empty or a bare name goes to uoaExport\\Font.")] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(fontsMulFilePath);

        if (!File.Exists(fontsMulFilePath))
            return "File not found: " + fontsMulFilePath;
        if (text?.Length > AsciiFontReader.MaxTextLength)
            return "text must be at most 500 characters.";

        try
        {
            var fonts = AsciiFontReader.ReadAll(fontsMulFilePath);
            if (fonts.Count == 0)
                return "No fonts found.";
            if (fontId < 0 || fontId >= fonts.Count)
                return string.Create(Invariant, $"Font {fontId} is out of range (0-{fonts.Count - 1}).");

            var image = AsciiFontReader.Render(fonts[fontId], text ?? string.Empty);
            if (image is null)
                return "Rendered text had zero width/height (empty or unsupported characters).";

            var path = ExportPathResolver.Resolve(outputPngPath, string.Create(Invariant, $"asciiText_{fontId}.png"), "Font");
            PngImageWriter.SaveRgbaAsPng(image.Rgba, image.Width, image.Height, path);
            return string.Create(Invariant, $"Rendered text with font {fontId} ({image.Width}x{image.Height}) to: {path}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to render ASCII text with font {fontId}: {ex.Message}");
        }
    }
}
