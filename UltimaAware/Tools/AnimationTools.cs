using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Lists and renders body animations in both storage formats: classic anim*.mul, and
/// AnimationFrame*.uop for bodies that mobtypes.txt flags as UOP.
/// </summary>
[McpServerToolType]
internal static class AnimationTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Lists every body ID in mobtypes.txt with its category and whether it uses the UOP or the classic Anim*.mul animation format.")]
    public static string ListAnimationBodies(
        [Description("Full path to mobtypes.txt.")] string mobTypesTxtFilePath,
        [Description("Optional category filter, for example 'human' or 'monster'. Case-insensitive substring.")] string? categoryFilter = null)
    {
        PathGuard.RequireFullyQualified(mobTypesTxtFilePath);

        if (!File.Exists(mobTypesTxtFilePath))
            return "File not found: " + mobTypesTxtFilePath;

        try
        {
            var bodies = AnimationCatalog.GetCatalogedBodies(mobTypesTxtFilePath);
            if (!string.IsNullOrWhiteSpace(categoryFilter))
                bodies = bodies.FindAll(b => b.Category.Contains(categoryFilter, StringComparison.OrdinalIgnoreCase));

            if (bodies.Count == 0)
                return "No bodies matched.";

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"{bodies.Count} bodies:");
            foreach (var (body, category, isUop) in bodies)
                sb.AppendLine(Invariant, $"  {body}\t{category}\t{FormatName(isUop)}");

            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Failed to list animation bodies: " + ex.Message;
        }
    }

    [McpServerTool]
    [Description("Lists which action numbers (0-79) have animation data for a body, in classic Anim*.mul or UOP format.")]
    public static string ListDefinedActions(
        [Description("Body (creature) ID.")] int body,
        [Description("Full path to the UO folder (anim*.idx and .mul, bodyconv.def, mobtypes.txt).")] string uoDirectoryPath,
        [Description("Full paths to AnimationFrame1.uop to AnimationFrame4.uop; only needed for UOP bodies.")] string[]? animationFrameUopFilePaths = null)
    {
        PathGuard.RequireFullyQualified(uoDirectoryPath);
        var uopPaths = RequireAllFullyQualified(animationFrameUopFilePaths);

        if (body < 0)
            return "body must be 0 or greater.";

        if (!Directory.Exists(uoDirectoryPath))
            return "Directory not found: " + uoDirectoryPath;

        try
        {
            bool isUop = MobTypesReader.IsUopBody(Path.Combine(uoDirectoryPath, "mobtypes.txt"), body);
            var actions = isUop
                ? AnimationCatalog.GetUopActions(uopPaths, body)
                : AnimationCatalog.GetClassicActions(uoDirectoryPath, body);

            if (actions.Count == 0)
            {
                return isUop
                    ? string.Create(Invariant, $"Body {body} is UOP-based but no defined actions were found (did you pass animationFrameUopFilePaths?).")
                    : string.Create(Invariant, $"No defined actions found for body {body} in classic Anim*.mul files.");
            }

            var list = string.Join(", ", actions.Select(a => a.ToString(Invariant)));
            return string.Create(Invariant, $"Body {body} ({FormatName(isUop)}) has {actions.Count} defined action(s): {list}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to list defined actions for body {body}: {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Renders every frame of one body, action and direction to numbered PNG files and returns their paths. Uses Anim*.mul or AnimationFrame*.uop depending on the body. Check the output by eye. Hue tinting is not supported.")]
    public static string RenderAnimationFrames(
        [Description("Body (creature) ID, for example 400 for a human.")] int body,
        [Description("Action number (0-79), for example 0 for walk. Use ListDefinedActions if unsure.")] int action,
        [Description("Facing direction (0-7). 0-4 are stored; 5-7 are mirrored copies of 3-1.")] int direction,
        [Description("Full path to the UO folder; required for classic (non-UOP) bodies.")] string? uoDirectoryPath = null,
        [Description("Full paths to AnimationFrame1.uop to AnimationFrame4.uop; required for UOP bodies.")] string[]? animationFrameUopFilePaths = null,
        [Description("Full path or file name prefix for the PNG files (<prefix>_frame<N>.png). Empty or a bare name goes to uoaExport\\Animation.")] string? outputPngPathPrefix = null)
    {
        var directory = string.IsNullOrWhiteSpace(uoDirectoryPath) ? null : uoDirectoryPath;
        if (directory is not null)
            PathGuard.RequireFullyQualified(directory, nameof(uoDirectoryPath));

        var uopPaths = RequireAllFullyQualified(animationFrameUopFilePaths);

        if (body < 0)
            return "body must be 0 or greater.";
        if (action is < 0 or >= AnimationReader.MaxActions)
            return "action must be 0 to 79.";
        if (direction is < 0 or > 7)
            return "direction must be 0 to 7.";

        try
        {
            bool isUop = directory is not null && MobTypesReader.IsUopBody(Path.Combine(directory, "mobtypes.txt"), body);
            bool useUop = isUop || (uopPaths.Length > 0 && directory is null);
            var existing = uopPaths.Where(File.Exists).ToArray();

            if (useUop)
            {
                if (uopPaths.Length == 0)
                    return string.Create(Invariant, $"Body {body} is UOP-based (per mobtypes.txt) but no animationFrameUopFilePaths were provided.");
                if (existing.Length == 0)
                    return "None of the provided animation UOP files exist: " + string.Join(", ", uopPaths);
            }
            else if (directory is null || !Directory.Exists(directory))
            {
                return string.Create(Invariant, $"uoDirectoryPath is required for classic (non-UOP) body {body} and must exist.");
            }

            var prefix = ResolvePrefix(outputPngPathPrefix, string.Create(Invariant, $"anim_{body}_{action}_{direction}"));
            var frames = useUop
                ? AnimationReader.GetFrames(existing, body, action, direction)
                : ClassicAnimationReader.GetFrames(directory!, body, action, direction);

            if (frames is null)
                return string.Create(Invariant, $"No animation data found for body {body}, action {action}, direction {direction}.");
            if (frames.Count == 0)
                return string.Create(Invariant, $"Body {body}, action {action}, direction {direction} resolved to zero frames.");

            var sb = new StringBuilder();
            sb.AppendLine(Invariant, $"Body {body} ({FormatName(useUop)}), action {action}, direction {direction}: {frames.Count} frame(s).");
            SaveFrames(sb, frames, prefix);
            return sb.ToString();
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to render animation (body {body}, action {action}, direction {direction}): {ex.Message} Use ListAnimationBodies and ListDefinedActions to check the body and action.");
        }
    }

    private static void SaveFrames(StringBuilder sb, List<AnimationFrameImage?> frames, string prefix)
    {
        bool saved = false;

        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i] is not { } frame)
            {
                sb.AppendLine(Invariant, $"  Frame {i}: empty/placeholder (no pixel data).");
                continue;
            }

            var path = string.Create(Invariant, $"{prefix}_frame{i}.png");
            PngImageWriter.SaveRgbaAsPng(frame.Rgba, frame.Width, frame.Height, path);
            sb.AppendLine(Invariant, $"  Frame {i}: {frame.Width}x{frame.Height}, center=({frame.CenterX},{frame.CenterY}) -> {path}");
            saved = true;
        }

        if (!saved)
            sb.AppendLine("Warning: every frame was an empty placeholder; this body, action and direction may not exist.");
    }

    // The prefix may be given with or without .png; a bad one throws ArgumentException.
    private static string ResolvePrefix(string? prefix, string defaultName)
    {
        var requested = string.IsNullOrWhiteSpace(prefix) || prefix.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            ? prefix
            : prefix + ".png";
        var path = ExportPathResolver.Resolve(requested, defaultName + ".png", "Animation");

        if (Path.GetFileNameWithoutExtension(path).Length == 0)
            throw new ArgumentException($"The output prefix needs a file name, got '{prefix}'.", nameof(prefix));

        return path[..^".png".Length];
    }

    private static string[] RequireAllFullyQualified(string[]? uopFilePaths)
    {
        var paths = uopFilePaths ?? [];
        foreach (var path in paths)
            PathGuard.RequireFullyQualified(path, nameof(uopFilePaths));

        return paths;
    }

    private static string FormatName(bool isUop) => isUop ? "UOP format" : "classic Anim*.mul";
}
