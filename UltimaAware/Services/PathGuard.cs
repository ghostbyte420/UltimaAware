using System.Runtime.CompilerServices;

namespace UltimaAware.Services;

/// <summary>
/// Rejects relative paths, which would silently resolve against the server's working directory.
/// </summary>
internal static class PathGuard
{
    public static void RequireFullyQualified(
        string path,
        [CallerArgumentExpression(nameof(path))] string? parameterName = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException($"A fully qualified path is required, got '{path}'.", parameterName);
    }
}
