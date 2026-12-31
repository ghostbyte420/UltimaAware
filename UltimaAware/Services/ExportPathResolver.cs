namespace UltimaAware.Services;

/// <summary>
/// Decides where an exported file is written. A full path is used as given. A bare file name,
/// or nothing, goes to uoaExport\category beside the solution that holds the running server.
/// Nothing is created here; the writer creates the folder.
/// </summary>
internal static class ExportPathResolver
{
    private const string ExportFolderName = "uoaExport";
    private const int MaxParentLevels = 8;

    /// <summary>
    /// Returns the full output path. The file must have the same extension as the default name,
    /// so an export can never overwrite a data file of another type.
    /// </summary>
    public static string Resolve(string? outputPath, string defaultFileName, string category)
        => Resolve(outputPath, defaultFileName, category, AppContext.BaseDirectory);

    /// <summary>The same, searching for the export folder from a chosen starting folder.</summary>
    public static string Resolve(string? outputPath, string defaultFileName, string category, string baseDirectory)
    {
        var requested = string.IsNullOrWhiteSpace(outputPath) ? defaultFileName : outputPath;
        var extension = Path.GetExtension(defaultFileName);

        if (!requested.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"The output file must end in {extension}, got '{requested}'.", nameof(outputPath));

        if (Path.IsPathFullyQualified(requested))
            return requested;

        // Separators and ':' are invalid file name characters, so "..\x" and "C:x" stop here.
        if (requested.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"Give a full path or a file name without folders, got '{requested}'.", nameof(outputPath));

        return Path.Combine(FindExportDirectory(baseDirectory), category, requested);
    }

    // The nearest solution root (.slnx, .sln or .mcp.json) wins, then the nearest project folder.
    private static string FindExportDirectory(string baseDirectory)
    {
        DirectoryInfo? directory = new(Path.TrimEndingDirectorySeparator(baseDirectory));
        string? projectFallback = null;

        for (int level = 0; level < MaxParentLevels && directory is not null; level++, directory = directory.Parent)
        {
            if (directory.EnumerateFiles("*.slnx").Any()
                || directory.EnumerateFiles("*.sln").Any()
                || File.Exists(Path.Combine(directory.FullName, ".mcp.json")))
            {
                return Path.Combine(directory.FullName, ExportFolderName);
            }

            if (projectFallback is null
                && (Directory.Exists(Path.Combine(directory.FullName, ".mcp")) || directory.EnumerateFiles("*.csproj").Any()))
            {
                projectFallback = Path.Combine(directory.FullName, ExportFolderName);
            }
        }

        return projectFallback ?? Path.Combine(baseDirectory, ExportFolderName);
    }
}
