using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using ModelContextProtocol.Server;
using UltimaAware.Services;

namespace UltimaAware.Tools;

/// <summary>
/// Tools that read an Ultima Online / RunUO / uoAvox folder: text files, classic
/// .idx/.mul pairs, UOP archives, tiledata.mul and map files.
/// </summary>
[McpServerToolType]
internal static class FileTools
{
    internal const int MaxTextBytes = 1024 * 1024;
    internal const int MaxPreviewBytes = 4096;
    internal const int MaxEntries = 1000;
    internal const int MaxListedFiles = 5000;
    internal const int MaxMapOutputWidth = 400;
    internal const int MaxMapOutputHeight = 200;

    // 1250 blocks of 8 tiles supports custom maps up to 10,000 x 10,000 tiles.
    internal const int MaxFacetBlocks = 1250;

    [McpServerTool]
    [Description("Returns the currently remembered UO folder path, or a message saying none is saved yet.")]
    public static string GetSavedUoDirectory()
    {
        return DirectoryService.LoadSavedDirectory()
            ?? "No UO folder has been saved yet. Call SetUoDirectory with a path first.";
    }

    [McpServerTool]
    [Description("Saves/confirms the UO folder path to remember for future tool calls.")]
    public static string SetUoDirectory(
        [Description("Full path to the UO/RunUO/uoAvox folder, e.g. D:\\UO")] string directoryPath)
    {
        PathGuard.RequireFullyQualified(directoryPath);
        if (!Directory.Exists(directoryPath))
            return $"That folder does not exist: {directoryPath}";

        DirectoryService.SaveDirectory(directoryPath);
        return $"Saved UO folder: {directoryPath}";
    }

    [McpServerTool]
    [Description("Lists EVERY file in the UO folder (recursively, regardless of extension - .mul, .idx, .uop, .def, .cfg, .txt, .bin, .dat, .exe, or anything else) with its extension and size. Stops after 5000 files.")]
    public static string ListUoFiles(
        [Description("Full path to the UO folder to scan.")] string directoryPath)
    {
        PathGuard.RequireFullyQualified(directoryPath);
        if (!Directory.Exists(directoryPath))
            return $"That folder does not exist: {directoryPath}";

        var sb = new StringBuilder();
        try
        {
            int count = 0;
            foreach (var file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
            {
                if (count++ == MaxListedFiles)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"Stopped at {MaxListedFiles} files; more exist. Scan a subfolder to see them.");
                    break;
                }

                var info = new FileInfo(file);
                sb.AppendLine(CultureInfo.InvariantCulture, $"{info.Name}\t{info.Extension}\t{info.Length} bytes");
            }
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to list {directoryPath}: {ex.Message}";
        }

        return sb.ToString();
    }

    [McpServerTool]
    [Description("Reads a plain text UO file (any text-based extension: .cfg, .txt, .def, .cs, .html, .xml, .json, etc.) and returns its contents. Files over 1 MB are refused.")]
    public static string ReadUoTextFile(
        [Description("Full path to the text file to read.")] string filePath)
    {
        PathGuard.RequireFullyQualified(filePath);
        if (!File.Exists(filePath))
            return $"File not found: {filePath}";

        long size = new FileInfo(filePath).Length;
        if (size > MaxTextBytes)
            throw new ArgumentException($"File is {size} bytes; the text limit is {MaxTextBytes} bytes.", nameof(filePath));

        return File.ReadAllText(filePath);
    }

    [McpServerTool]
    [Description("Reads raw bytes from ANY file regardless of extension (.mul, .bin, .dat, .def, .idx, .rle, .tbp, or unrecognized types) and returns a hex preview. Use this for files that don't have a dedicated reader (e.g. a .mul file with no matching .idx, or an unfamiliar client data file) so you can still inspect its contents.")]
    public static string ReadBinaryFilePreview(
        [Description("Full path to the file to read.")] string filePath,
        [Description("Byte offset to start reading from.")] long offset = 0,
        [Description("How many bytes to read/show as hex, 0 to 4096 (also capped by the file's remaining length).")] int length = 256)
    {
        PathGuard.RequireFullyQualified(filePath);
        RequireBetween(length, 0, MaxPreviewBytes);
        if (!File.Exists(filePath))
            return $"File not found: {filePath}";

        try
        {
            var info = new FileInfo(filePath);
            if (offset < 0 || offset > info.Length)
                return $"Offset {offset} is out of range for a file of {info.Length} bytes.";

            int toRead = (int)Math.Min(length, info.Length - offset);
            if (toRead <= 0)
                return $"File is {info.Length} bytes; nothing to read at offset {offset}.";

            using var stream = File.OpenRead(filePath);
            stream.Seek(offset, SeekOrigin.Begin);
            var buffer = new byte[toRead];
            stream.ReadExactly(buffer);

            var hex = Convert.ToHexString(buffer);
            return $"File: {filePath} ({info.Length} total bytes). Showing {toRead} byte(s) starting at offset {offset} (hex): {hex}";
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to read {filePath}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Reads a classic .idx file and lists its entries (offset, length, extra) for a matching .mul file.")]
    public static string ListMulEntries(
        [Description("Full path to the .idx file, e.g. artidx.mul's index file.")] string idxFilePath,
        [Description("Maximum number of entries to return, 0 to 1000 (to avoid huge output).")] int maxEntries = 50)
    {
        PathGuard.RequireFullyQualified(idxFilePath);
        RequireBetween(maxEntries, 0, MaxEntries);
        if (!File.Exists(idxFilePath))
            return $"File not found: {idxFilePath}";

        try
        {
            var entries = MulIdxReader.ReadIndex(idxFilePath);
            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"Total entries: {entries.Count}");

            foreach (var entry in entries.Take(maxEntries))
                sb.AppendLine(CultureInfo.InvariantCulture, $"#{entry.Index}: offset={entry.Offset}, length={entry.Length}, extra={entry.Extra}");

            return sb.ToString();
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to read {idxFilePath}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Extracts the raw bytes of one entry from a .mul file (using its .idx table) and returns a hex preview.")]
    public static string ReadMulEntryPreview(
        [Description("Full path to the .idx file.")] string idxFilePath,
        [Description("Full path to the matching .mul file.")] string mulFilePath,
        [Description("Which entry index to read.")] int entryIndex,
        [Description("How many bytes to show in the preview, 0 to 4096.")] int previewBytes = 32)
    {
        PathGuard.RequireFullyQualified(idxFilePath);
        PathGuard.RequireFullyQualified(mulFilePath);
        RequireBetween(previewBytes, 0, MaxPreviewBytes);
        if (!File.Exists(idxFilePath))
            return $"File not found: {idxFilePath}";
        if (!File.Exists(mulFilePath))
            return $"File not found: {mulFilePath}";

        try
        {
            var entry = MulIdxReader.ReadEntryAt(idxFilePath, entryIndex);
            if (entry is null)
                return $"No entry found at index {entryIndex}.";

            var data = MulIdxReader.ReadEntryData(mulFilePath, entry);
            var previewLength = Math.Min(previewBytes, data.Length);
            var hex = Convert.ToHexString(data, 0, previewLength);

            return $"Entry #{entryIndex}: {data.Length} total bytes. First {previewLength} bytes (hex): {hex}";
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to read entry #{entryIndex}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Searches tiledata.mul for item names matching the search text and returns their tile/item IDs.")]
    public static string FindItemIdByName(
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Text to search for in item names, e.g. 'sandals'.")] string searchText)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);
        if (!File.Exists(tileDataFilePath))
            return $"File not found: {tileDataFilePath}";

        try
        {
            var matches = TileDataReader.FindByName(tileDataFilePath, searchText);
            if (matches.Count == 0)
                return $"No items found matching '{searchText}'.";

            var sb = new StringBuilder();
            foreach (var match in matches)
                sb.AppendLine(CultureInfo.InvariantCulture, $"ID 0x{match.TileId:X4} ({match.TileId}): \"{match.Name}\" [{(match.IsStaticItem ? "static/item" : "land")}]");

            return sb.ToString();
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to search {tileDataFilePath}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Gets complete tiledata.mul metadata for a LAND tile ID (0 to 16383): name, texture ID, and decoded flag names (e.g. Wet, Impassable, NoDiagonal).")]
    public static string GetLandTile(
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Land tile ID from 0 through 16383.")] int tileId)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);
        if (!File.Exists(tileDataFilePath))
            return $"File not found: {tileDataFilePath}";

        try
        {
            var detail = TileDataReader.GetLandDetail(tileDataFilePath, tileId);
            var flagList = detail.FlagNames.Count > 0 ? string.Join(", ", detail.FlagNames) : "(none)";
            return $"Land tile 0x{detail.TileId:X4} ({detail.TileId}): \"{detail.Name}\", textureId=0x{detail.TextureId:X4}, flags=[{flagList}] (raw=0x{(ulong)detail.Flags:X})";
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to read land tile 0x{tileId:X4}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Gets complete tiledata.mul metadata for an ITEM/static tile ID (0x4000+): name, decoded flag names (e.g. Wearable, Surface, LightSource), and remaining raw attribute bytes (weight/quality/hue/height/etc., as hex, since their exact byte order varies by client version).")]
    public static string GetItemTile(
        [Description("Full path to tiledata.mul.")] string tileDataFilePath,
        [Description("Item tile ID in decimal, such as 0x0EED expressed as 3821 (must be >= 16384).")] int tileId)
    {
        PathGuard.RequireFullyQualified(tileDataFilePath);
        if (!File.Exists(tileDataFilePath))
            return $"File not found: {tileDataFilePath}";

        try
        {
            var detail = TileDataReader.GetItemDetail(tileDataFilePath, tileId);
            var flagList = detail.FlagNames.Count > 0 ? string.Join(", ", detail.FlagNames) : "(none)";
            return $"Item tile 0x{detail.TileId:X4} ({detail.TileId}): \"{detail.Name}\", flags=[{flagList}] (raw=0x{(ulong)detail.Flags:X}), rawAttributes(hex)={detail.RawAttributesHex}";
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to read item tile 0x{tileId:X4}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Reads a .uop archive (e.g. map1LegacyMUL.uop, artLegacyMUL.uop) and lists its entries (offset, compressed/decompressed length, hash) in on-disk order.")]
    public static string ListUopEntries(
        [Description("Full path to the .uop file.")] string uopFilePath,
        [Description("Maximum number of entries to return, 0 to 1000 (to avoid huge output).")] int maxEntries = 50)
    {
        PathGuard.RequireFullyQualified(uopFilePath);
        RequireBetween(maxEntries, 0, MaxEntries);
        if (!File.Exists(uopFilePath))
            return $"File not found: {uopFilePath}";

        try
        {
            var entries = UopFileReader.ReadEntries(uopFilePath);
            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"Total entries: {entries.Count}");

            foreach (var entry in entries.Take(maxEntries))
                sb.AppendLine(CultureInfo.InvariantCulture, $"#{entry.Index}: offset={entry.Offset}, compressedLength={entry.CompressedLength}, decompressedLength={entry.DecompressedLength}, hash={entry.Hash}, compressionFlag={entry.CompressionFlag}");

            return sb.ToString();
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to read UOP file: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Extracts (and zlib-decompresses if needed) the bytes of one entry from a .uop archive and returns a hex preview.")]
    public static string ReadUopEntryPreview(
        [Description("Full path to the .uop file.")] string uopFilePath,
        [Description("Which entry index to read (in on-disk block order, as returned by ListUopEntries).")] int entryIndex,
        [Description("How many bytes to show in the preview, 0 to 4096.")] int previewBytes = 32)
    {
        PathGuard.RequireFullyQualified(uopFilePath);
        RequireBetween(previewBytes, 0, MaxPreviewBytes);
        if (!File.Exists(uopFilePath))
            return $"File not found: {uopFilePath}";

        try
        {
            var entry = UopFileReader.ReadEntries(uopFilePath).Find(e => e.Index == entryIndex);
            if (entry is null)
                return $"No entry found at index {entryIndex}.";

            var data = UopFileReader.ReadEntryData(uopFilePath, entry);
            var previewLength = Math.Min(previewBytes, data.Length);
            var hex = Convert.ToHexString(data, 0, previewLength);

            return $"Entry #{entryIndex}: {data.Length} total bytes (decompressed). First {previewLength} bytes (hex): {hex}";
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to read/decompress entry #{entryIndex}: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("Renders a downsampled ASCII terrain map from a facet's map file, using average block altitude. Useful for a quick visual overview of a facet.")]
    public static string RenderMapAscii(
        [Description("Full path to the facet's map file: either a newer map*LegacyMUL.uop (e.g. map1LegacyMUL.uop) or a legacy flat mapN.mul (e.g. map1.mul) - both are auto-detected.")] string uopFilePath,
        [Description("Width in characters of the ASCII output, 1 to 400.")] int outputWidth = 100,
        [Description("Height in characters of the ASCII output, 1 to 200.")] int outputHeight = 50,
        [Description("Width of the facet in 8x8-tile blocks, 1 to 1250 (768 for facets 0/1, 288 for facet 2/5, 160 for facet 3, 181 for facet 4).")] int facetWidthBlocks = 768,
        [Description("Height of the facet in 8x8-tile blocks, 1 to 1250 (512 for facets 0/1, 200 for facet 2/5, 512 for facet 3, 108 for facet 4).")] int facetHeightBlocks = 512)
    {
        PathGuard.RequireFullyQualified(uopFilePath);
        RequireBetween(outputWidth, 1, MaxMapOutputWidth);
        RequireBetween(outputHeight, 1, MaxMapOutputHeight);
        RequireBetween(facetWidthBlocks, 1, MaxFacetBlocks);
        RequireBetween(facetHeightBlocks, 1, MaxFacetBlocks);
        if (!File.Exists(uopFilePath))
            return $"File not found: {uopFilePath}";

        try
        {
            return MapAsciiRenderer.Render(uopFilePath, outputWidth, outputHeight, facetWidthBlocks, facetHeightBlocks);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return $"Failed to render map: {ex.Message}";
        }
    }

    private static bool IsReadFailure(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException;

    private static void RequireBetween(
        int value,
        int min,
        int max,
        [CallerArgumentExpression(nameof(value))] string? parameterName = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, min, parameterName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, max, parameterName);
    }
}
