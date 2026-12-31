using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>Renders light source bitmaps from light.mul to PNG files.</summary>
[McpServerToolType]
internal static class LightTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool]
    [Description("Renders a light from light.mul/lightidx.mul to a grayscale PNG file and returns the saved path.")]
    public static string RenderLight(
        [Description("Full path to lightidx.mul.")] string lightIdxFilePath,
        [Description("Full path to light.mul.")] string lightMulFilePath,
        [Description("Light index, for example 0.")] int lightId,
        [Description("Full path, or a file name without folders, ending in .png. Empty or a bare name goes to uoaExport\\Light.")] string? outputPngPath = null)
    {
        PathGuard.RequireFullyQualified(lightIdxFilePath);
        PathGuard.RequireFullyQualified(lightMulFilePath);

        if (!File.Exists(lightIdxFilePath))
            return "File not found: " + lightIdxFilePath;
        if (!File.Exists(lightMulFilePath))
            return "File not found: " + lightMulFilePath;

        if (lightId < 0)
            return "lightId must be 0 or greater.";

        try
        {
            var path = ExportPathResolver.Resolve(outputPngPath, string.Create(Invariant, $"light{lightId}.png"), "Light");
            var image = LightReader.GetLight(lightIdxFilePath, lightMulFilePath, lightId);
            if (image is null)
                return string.Create(Invariant, $"Light {lightId} was not found or has no bitmap data.");

            PngImageWriter.SaveRgbaAsPng(image.Rgba, image.Width, image.Height, path);
            return string.Create(Invariant, $"Rendered light {lightId} ({image.Width}x{image.Height}) to: {path}");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return string.Create(Invariant, $"Failed to render light {lightId}: {ex.Message}");
        }
    }

    [McpServerTool]
    [Description("Gets the number of light records in lightidx.mul, including unused ones.")]
    public static string GetLightCount(
        [Description("Full path to lightidx.mul.")] string lightIdxFilePath)
    {
        PathGuard.RequireFullyQualified(lightIdxFilePath);

        if (!File.Exists(lightIdxFilePath))
            return "File not found: " + lightIdxFilePath;

        try
        {
            return string.Create(Invariant, $"{LightReader.GetCount(lightIdxFilePath)} defined light(s).");
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Failed to get light count: " + ex.Message;
        }
    }
}
