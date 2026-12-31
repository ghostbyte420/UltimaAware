namespace UltimaAware.Services;

/// <summary>One glyph: Width x Height 16-bit colors, where 0 is transparent.</summary>
internal sealed record AsciiGlyph(int Width, int Height, ushort[] Pixels);

/// <summary>One font of fonts.mul. Glyph 0 is character 0x20; a missing glyph is null.</summary>
internal sealed record AsciiFont(int FontId, int Height, AsciiGlyph?[] Glyphs);

/// <summary>A rendered line of text as RGBA bytes.</summary>
internal sealed record RenderedText(byte[] Rgba, int Width, int Height);

/// <summary>
/// Reads fonts.mul: up to 10 fonts, each a header byte and 224 glyphs. A glyph is width, height,
/// an unused byte and then width x height 16-bit colors stored with bit 15 flipped.
/// </summary>
internal static class AsciiFontReader
{
    public const int MaxTextLength = 500;

    private const int FontCount = 10;
    private const int GlyphsPerFont = 224;
    private const int FirstCharacter = 0x20;
    private const int PrintableAscii = 96;
    private const long MaxFileSize = 16 * 1024 * 1024;

    /// <summary>Reads every font in the file.</summary>
    public static List<AsciiFont> ReadAll(string fontsMulFilePath)
    {
        using var stream = File.OpenRead(fontsMulFilePath);
        if (stream.Length > MaxFileSize)
            throw new InvalidDataException("fonts.mul is larger than 16 MB.");

        using var reader = new BinaryReader(stream);
        var fonts = new List<AsciiFont>();

        for (int font = 0; font < FontCount && stream.Position < stream.Length; font++)
        {
            reader.ReadByte();
            var glyphs = new AsciiGlyph?[GlyphsPerFont];
            int fontHeight = 0;

            for (int k = 0; k < GlyphsPerFont && stream.Position + 3 <= stream.Length; k++)
            {
                int width = reader.ReadByte();
                int height = reader.ReadByte();
                reader.ReadByte();

                if (width == 0 || height == 0)
                    continue;

                if (stream.Position + width * height * 2 > stream.Length)
                    throw new InvalidDataException($"fonts.mul ends inside glyph {k} of font {font}.");

                var pixels = new ushort[width * height];
                for (int i = 0; i < pixels.Length; i++)
                {
                    ushort raw = reader.ReadUInt16();
                    pixels[i] = raw == 0 ? (ushort)0 : (ushort)(raw ^ 0x8000);
                }

                glyphs[k] = new AsciiGlyph(width, height, pixels);

                // The font height comes from the ASCII range only.
                if (k < PrintableAscii)
                    fontHeight = Math.Max(fontHeight, height);
            }

            fonts.Add(new AsciiFont(font, fontHeight, glyphs));
        }

        return fonts;
    }

    /// <summary>
    /// Draws the text on one line, glyphs side by side and aligned at the top. Characters outside
    /// 0x20-0xFF and characters without a glyph are skipped. Null if nothing is left to draw.
    /// </summary>
    public static RenderedText? Render(AsciiFont font, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MaxTextLength);

        var glyphs = new List<AsciiGlyph>();
        int width = 0;
        int height = 0;

        foreach (char character in text)
        {
            int index = character - FirstCharacter;
            if (index < 0 || index >= GlyphsPerFont || font.Glyphs[index] is not { } glyph)
                continue;

            glyphs.Add(glyph);
            width += glyph.Width;
            height = Math.Max(height, glyph.Height);
        }

        if (glyphs.Count == 0)
            return null;

        PngImageWriter.RequirePixelLimit(width, height);
        var rgba = new byte[width * height * 4];
        int left = 0;

        foreach (var glyph in glyphs)
        {
            for (int y = 0; y < glyph.Height; y++)
            {
                for (int x = 0; x < glyph.Width; x++)
                {
                    ushort color = glyph.Pixels[y * glyph.Width + x];
                    if (color != 0)
                        Rgb555.WriteOpaque(rgba, y * width + left + x, color);
                }
            }

            left += glyph.Width;
        }

        return new RenderedText(rgba, width, height);
    }
}
