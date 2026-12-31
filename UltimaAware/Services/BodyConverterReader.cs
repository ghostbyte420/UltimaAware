using System.Globalization;

namespace UltimaAware.Services;

/// <summary>
/// Reads bodyconv.def, which says which bodies are stored in anim2.mul to anim6.mul instead of
/// anim.mul. Each line is "body anim2 anim3 anim4 anim5 anim6"; -1 means not in that file.
/// </summary>
internal static class BodyConverterReader
{
    private const int BaseFileType = 1;
    private const int LastColumn = 5;

    private static readonly char[] Separators = ['\t', ' '];

    /// <summary>The animation file (1 to 6) and body number within it; unlisted bodies stay in file 1.</summary>
    public static (int FileType, int ResolvedBody) Resolve(string bodyConvDefPath, int body)
    {
        if (!File.Exists(bodyConvDefPath))
            return (BaseFileType, body);

        foreach (var rawLine in File.ReadLines(bodyConvDefPath))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            var parts = line.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !TryParse(parts[0], out int original) || original != body)
                continue;

            // The first column that is not -1 wins: column 1 is anim2, column 5 is anim6.
            for (int column = 1; column < parts.Length && column <= LastColumn; column++)
            {
                if (TryParse(parts[column], out int fileBody) && fileBody != -1)
                    return (column + 1, fileBody);
            }

            break;
        }

        return (BaseFileType, body);
    }

    private static bool TryParse(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
}
