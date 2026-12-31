using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UltimaAware.Services;

/// <summary>
/// Read-only helpers that identify a file from its header bytes, decode Windows program
/// headers, show raw bytes as labeled numbers and search source code for a file name.
/// </summary>
internal static class BinaryAnalyzer
{
    private const long MaxFullReadBytes = 64L * 1024 * 1024;
    private const int HeadBytes = 4096;
    private const int MaxSourceFiles = 20_000;
    private const int MaxImports = 200;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private sealed record Section(string Name, uint VirtualAddress, uint VirtualSize, uint RawPointer, uint RawSize);

    public static string Analyze(string filePath)
    {
        long length = new FileInfo(filePath).Length;
        var sb = new StringBuilder();
        sb.AppendLine(Invariant, $"File: {filePath}");
        sb.AppendLine(Invariant, $"Size: {length} bytes");

        if (length == 0)
        {
            sb.AppendLine("Kind: empty file.");
            sb.AppendLine("Like you're 3: an empty box with nothing inside.");
            return sb.ToString();
        }

        var head = new byte[(int)Math.Min(length, HeadBytes)];
        using (var stream = File.OpenRead(filePath))
            stream.ReadExactly(head);

        if (StartsWith(head, 0x4D, 0x5A))
        {
            if (length > MaxFullReadBytes)
                sb.AppendLine("Kind: Windows program (starts with MZ), but it is too big to analyze safely here.");
            else
                AnalyzePe(File.ReadAllBytes(filePath), sb);
        }
        else
        {
            DescribeKind(head, length, sb);
        }

        return sb.ToString();
    }

    public static string ViewAsValues(string filePath, long offset, int length)
    {
        long fileLength = new FileInfo(filePath).Length;
        if (offset < 0 || offset >= fileLength)
            return string.Create(Invariant, $"Offset {offset} is out of range for a file of {fileLength} bytes.");

        int toRead = (int)Math.Min(Math.Clamp(length, 4, 512), fileLength - offset);
        toRead -= toRead % 4;
        if (toRead < 4)
            return "Fewer than 4 bytes remain at that offset.";

        var buffer = new byte[toRead];
        using (var stream = File.OpenRead(filePath))
        {
            stream.Seek(offset, SeekOrigin.Begin);
            stream.ReadExactly(buffer);
        }

        var values = new uint[toRead / 4];
        var sb = new StringBuilder();
        sb.AppendLine(Invariant, $"File: {filePath} ({fileLength} bytes). Showing {toRead} bytes from offset {offset} as little-endian numbers.");
        sb.AppendLine("offset | u32 decimal | u32 hex | u16 low, u16 high | text");

        for (int i = 0; i < values.Length; i++)
        {
            int p = i * 4;
            values[i] = BitConverter.ToUInt32(buffer, p);
            var text = new string(buffer.Skip(p).Take(4).Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray());
            sb.AppendLine(Invariant, $"{offset + p,8} | {values[i],11} | 0x{values[i]:X8} | {BitConverter.ToUInt16(buffer, p)}, {BitConverter.ToUInt16(buffer, p + 2)} | {text}");
        }

        var patterns = FindCountedPairs(values, offset);
        sb.AppendLine();
        sb.AppendLine(patterns.Count > 0
            ? "Pattern found ('count, then that many numbered pairs'):\n" + string.Join("\n", patterns)
            : "No 'count, then numbered pairs' pattern found in this window. That does not prove there is none elsewhere.");
        sb.AppendLine("These are raw numbers. What they MEAN is not proven until you find the code that reads this file.");
        return sb.ToString();
    }

    /// <summary>Searches .cs files below the folder for a file name, skipping bin and obj.</summary>
    public static string FindUsage(string sourceFolder, string fileName, int maxResults, int maxFiles = MaxSourceFiles)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(stem))
            return "Please give a file name such as housing.bin.";

        var word = new Regex(
            $"(?<![A-Za-z0-9]){Regex.Escape(stem)}(?![A-Za-z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        var strong = new List<string>();
        var weak = new List<string>();
        int strongCount = 0;
        int weakCount = 0;
        int filesScanned = 0;
        bool stopped = false;

        foreach (var file in Directory.EnumerateFiles(sourceFolder, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(Path.GetRelativePath(sourceFolder, file)))
                continue;

            if (filesScanned >= maxFiles)
            {
                stopped = true;
                break;
            }

            filesScanned++;
            int lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                if (!word.IsMatch(line))
                    continue;

                bool exact = line.Contains(fileName, StringComparison.OrdinalIgnoreCase);
                if (exact)
                    strongCount++;
                else
                    weakCount++;

                var group = exact ? strong : weak;
                if (group.Count < maxResults)
                    group.Add(string.Create(Invariant, $"{file}:{lineNumber}: {line.Trim()}"));
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine(Invariant, $"Searched {filesScanned} .cs files in {sourceFolder}.");
        if (stopped)
            sb.AppendLine(Invariant, $"Stopped at {maxFiles} files. Search a smaller folder to cover the rest.");

        sb.AppendLine(Invariant, $"Exact file name '{fileName}' found: {strongCount}");
        foreach (var entry in strong)
            sb.AppendLine(Invariant, $"  {entry}");

        sb.AppendLine(Invariant, $"Only the word '{stem}' found (names, comments; often unrelated): {weakCount}");
        foreach (var entry in weak)
            sb.AppendLine(Invariant, $"  {entry}");

        if (strongCount == 0)
            sb.AppendLine("NOTHING FOUND that opens this file by name. A name built from pieces at runtime could still be missed; this search cannot prove the file is unused.");

        return sb.ToString();
    }

    private static bool IsBuildOutput(string relativePath)
    {
        var folders = relativePath.Split(Path.DirectorySeparatorChar);
        return folders.SkipLast(1).Any(f =>
            f.Equals("bin", StringComparison.OrdinalIgnoreCase) || f.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    private static bool StartsWith(byte[] data, params ReadOnlySpan<byte> magic)
        => data.AsSpan().StartsWith(magic);

    private static void DescribeKind(byte[] head, long length, StringBuilder sb)
    {
        if (StartsWith(head, 0x4D, 0x59, 0x50, 0x00))
        {
            sb.AppendLine("Kind: UOP archive (starts with MYP). A container holding many smaller files inside it.");
            sb.AppendLine("Like you're 3: a toy chest with many small toys packed inside. Use list_uop_entries to see them.");
        }
        else if (StartsWith(head, 0x89, 0x50, 0x4E, 0x47))
        {
            sb.AppendLine("Kind: PNG picture.");
            sb.AppendLine("Like you're 3: a photograph.");
        }
        else if (StartsWith(head, 0x50, 0x4B, 0x03, 0x04))
        {
            sb.AppendLine("Kind: ZIP archive.");
            sb.AppendLine("Like you're 3: a zipped-up bag of files.");
        }
        else if (StartsWith(head, 0x52, 0x49, 0x46, 0x46))
        {
            sb.AppendLine("Kind: RIFF container (commonly WAV sound or AVI video).");
        }
        else if (head.Length >= 2 && head[0] == 0x78 && head[1] is 0x01 or 0x5E or 0x9C or 0xDA)
        {
            sb.AppendLine("Kind: probably zlib-compressed data (header 78 xx). This is a guess from two bytes.");
        }
        else if (LooksLikeText(head))
        {
            sb.AppendLine("Kind: plain text. Use read_uo_text_file to read it.");
            sb.AppendLine("Like you're 3: a note written in letters you can read.");
        }
        else
        {
            sb.AppendLine("Kind: UNKNOWN. No known header was recognized, so I will not guess what it is.");
            if (length % 4 == 0)
                sb.AppendLine("Hint: the size is a multiple of 4, so it could be a list of 32-bit numbers. Try view_binary_as_values.");

            sb.AppendLine("Next step: use find_file_usage_in_source to find the code that opens this file.");
        }
    }

    private static bool LooksLikeText(byte[] head)
    {
        int printable = head.Count(b => b is 9 or 10 or 13 || (b >= 32 && b < 127));
        return printable >= head.Length * 0.95;
    }

    private static void AnalyzePe(byte[] data, StringBuilder sb)
    {
        if (data.Length < 0x40)
        {
            sb.AppendLine("Kind: starts with MZ but is too short to be a valid program.");
            return;
        }

        // Compared by subtraction so a huge header offset cannot overflow.
        int pe = BitConverter.ToInt32(data, 0x3C);
        if (pe <= 0 || pe > data.Length - 24 || !data.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8))
        {
            sb.AppendLine("Kind: old DOS program (MZ header, no Windows PE header).");
            return;
        }

        ushort machine = BitConverter.ToUInt16(data, pe + 4);
        ushort sectionCount = BitConverter.ToUInt16(data, pe + 6);
        uint timestamp = BitConverter.ToUInt32(data, pe + 8);
        ushort optionalSize = BitConverter.ToUInt16(data, pe + 20);
        ushort characteristics = BitConverter.ToUInt16(data, pe + 22);
        int opt = pe + 24;
        if (opt > data.Length - 96)
        {
            sb.AppendLine("Kind: Windows program, but its header is cut off.");
            return;
        }

        bool plus = BitConverter.ToUInt16(data, opt) == 0x20B;
        ushort subsystem = BitConverter.ToUInt16(data, opt + 68);
        int directories = opt + (plus ? 112 : 96);
        uint directoryCount = directories <= data.Length ? BitConverter.ToUInt32(data, directories - 4) : 0;

        string arch = machine switch
        {
            0x14C => "32-bit (x86)",
            0x8664 => "64-bit (x64)",
            0xAA64 => "64-bit (ARM64)",
            _ => string.Create(Invariant, $"unknown machine 0x{machine:X}")
        };
        string subsystemName = subsystem switch
        {
            2 => "windowed app (GUI)",
            3 => "console app",
            _ => string.Create(Invariant, $"subsystem {subsystem}")
        };
        string kind = (characteristics & 0x2000) != 0 ? "library (DLL)" : "program (EXE)";
        uint comRva = directoryCount > 14 && directories <= data.Length - 15 * 8
            ? BitConverter.ToUInt32(data, directories + 14 * 8)
            : 0;

        sb.AppendLine(Invariant, $"Kind: Windows {kind}, {arch}, {subsystemName}.");
        sb.AppendLine(Invariant, $"Built (from header timestamp, may be faked): {DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine(comRva != 0
            ? "Made with: .NET (managed code). Its inner code can be read with a .NET decompiler."
            : "Made with: native code (C/C++ style). Not .NET.");

        var sections = ReadSections(data, opt + optionalSize, sectionCount);
        sb.AppendLine(Invariant, $"Sections: {string.Join(", ", sections.Select(s => s.Name))}");

        uint importRva = directoryCount > 1 && directories <= data.Length - 16
            ? BitConverter.ToUInt32(data, directories + 8)
            : 0;
        var imports = ReadImportNames(data, sections, importRva);
        if (imports.Count > 0)
            sb.AppendLine(Invariant, $"Uses these system libraries ({imports.Count}): {string.Join(", ", imports)}");

        var strings = ReadAsciiStrings(data, 8, 30);
        if (strings.Count > 0)
        {
            sb.AppendLine("Readable text found inside (first few):");
            foreach (var s in strings)
                sb.AppendLine(Invariant, $"  {s}");
        }

        sb.AppendLine("Like you're 3: this is a robot toy that does things by itself. It does not hold information for other things to read.");
        sb.AppendLine("Not proven: what this program is FOR. Header facts only say what it is made of.");
    }

    private static List<Section> ReadSections(byte[] data, int start, int count)
    {
        var list = new List<Section>();
        for (int i = 0; i < count; i++)
        {
            int p = start + i * 40;
            if (p > data.Length - 40)
                break;

            list.Add(new Section(
                Encoding.ASCII.GetString(data, p, 8).TrimEnd('\0'),
                BitConverter.ToUInt32(data, p + 12),
                BitConverter.ToUInt32(data, p + 8),
                BitConverter.ToUInt32(data, p + 20),
                BitConverter.ToUInt32(data, p + 16)));
        }

        return list;
    }

    private static long RvaToOffset(List<Section> sections, uint rva)
    {
        foreach (var s in sections)
        {
            long size = Math.Max(s.VirtualSize, s.RawSize);
            if (rva >= s.VirtualAddress && rva < s.VirtualAddress + size)
                return (long)s.RawPointer + (rva - s.VirtualAddress);
        }

        return -1;
    }

    private static List<string> ReadImportNames(byte[] data, List<Section> sections, uint importRva)
    {
        var names = new List<string>();
        long offset = importRva == 0 ? -1 : RvaToOffset(sections, importRva);
        if (offset < 0)
            return names;

        for (int i = 0; i < MaxImports; i++)
        {
            long p = offset + i * 20L;
            if (p + 20 > data.Length)
                break;

            uint nameRva = BitConverter.ToUInt32(data, (int)p + 12);
            long nameOffset = nameRva == 0 ? -1 : RvaToOffset(sections, nameRva);
            if (nameOffset < 0 || nameOffset >= data.Length)
                break;

            int end = (int)nameOffset;
            while (end < data.Length && data[end] != 0 && end - nameOffset < 128)
                end++;

            names.Add(Encoding.ASCII.GetString(data, (int)nameOffset, end - (int)nameOffset));
        }

        return names;
    }

    private static List<string> ReadAsciiStrings(byte[] data, int minLength, int maxCount)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var current = new StringBuilder();

        for (int i = 0; i <= data.Length && found.Count < maxCount; i++)
        {
            byte b = i < data.Length ? data[i] : (byte)0;
            if (b >= 32 && b < 127)
            {
                current.Append((char)b);
                continue;
            }

            if (current.Length >= minLength)
            {
                string s = current.ToString();
                if (LooksReadable(s) && !s.StartsWith("!This program", StringComparison.Ordinal) && seen.Add(s))
                    found.Add(s.Length > 120 ? s[..120] : s);
            }

            current.Clear();
        }

        return found;
    }

    private static bool LooksReadable(string s)
    {
        int letters = s.Count(char.IsLetter);
        int odd = s.Count(ch => !char.IsLetterOrDigit(ch) && ch is not (' ' or '.' or '_' or '-' or '\\' or '/' or ':'));
        return letters >= s.Length * 0.6 && odd <= s.Length * 0.1
            && (s.Contains(' ') || s.Contains('.') || s.Contains('_'));
    }

    private static List<string> FindCountedPairs(uint[] values, long offset)
    {
        var patterns = new List<string>();
        for (int i = 0; i < values.Length; i++)
        {
            uint count = values[i];
            if (count < 3 || count > 4096)
                continue;

            int matched = 0;
            for (uint k = 1; k <= count; k++)
            {
                long index = i + 2L * k - 1;
                if (index >= values.Length)
                    break;

                if (values[index] != k)
                {
                    matched = -1;
                    break;
                }

                matched++;
            }

            if (matched >= 3)
            {
                string note = matched < count
                    ? string.Create(Invariant, $" (window ends after {matched} of {count} pairs)")
                    : "";
                patterns.Add(string.Create(Invariant, $"At offset {offset + i * 4L}: count={count}, then pairs of (number 1..{count}, value){note}."));
                i += 2 * matched;
            }
        }

        return patterns;
    }
}
