namespace UltimaAware.Services;

/// <summary>Reads uncompressed 8-bit indexed BMP files as one palette index per pixel, top row first.</summary>
internal static class BmpIndexReader
{
    public const int MaxDimension = 10000;

    private const int HeaderBytes = 54;
    private const long MaxFileBytes = (long)MaxDimension * MaxDimension + 1024 * 1024;

    public static bool TryRead(string path, out byte[] indices, out int width, out int height, out string error)
    {
        indices = [];
        width = height = 0;
        error = "";
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
            {
                error = "BMP file is larger than a 10,000 x 10,000 image.";
                return false;
            }

            byte[] data = File.ReadAllBytes(path);
            if (data.Length < HeaderBytes || data[0] != 'B' || data[1] != 'M')
            {
                error = "Not a BMP file.";
                return false;
            }

            int dataOffset = BitConverter.ToInt32(data, 10);
            int headerSize = BitConverter.ToInt32(data, 14);
            int w = BitConverter.ToInt32(data, 18);
            int signedHeight = BitConverter.ToInt32(data, 22);
            short bitsPerPixel = BitConverter.ToInt16(data, 28);
            int compression = BitConverter.ToInt32(data, 30);

            if (headerSize < 40)
                error = "Unsupported BMP header (old OS/2 format).";
            else if (bitsPerPixel != 8)
                error = $"BMP is {bitsPerPixel}-bit; MapCreator needs 8-bit indexed (pixel index = terrain/altitude ID).";
            else if (compression != 0)
                error = "Compressed (RLE) BMP is not supported.";
            else if (w <= 0 || w > MaxDimension || signedHeight == 0 || signedHeight < -MaxDimension || signedHeight > MaxDimension)
                error = "Invalid BMP size (1 to 10,000 pixels per side).";
            else if (dataOffset < HeaderBytes)
                error = "Invalid BMP pixel data offset.";
            if (error.Length > 0)
                return false;

            int h = Math.Abs(signedHeight);
            int stride = (w + 3) & ~3;
            if ((long)dataOffset + (long)stride * h > data.Length)
            {
                error = "BMP pixel data is truncated.";
                return false;
            }

            var pixels = new byte[w * h];
            for (int row = 0; row < h; row++)
            {
                int sourceRow = signedHeight > 0 ? h - 1 - row : row;
                Buffer.BlockCopy(data, dataOffset + sourceRow * stride, pixels, row * w, w);
            }

            indices = pixels;
            width = w;
            height = h;
            return true;
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            error = ex.Message;
            return false;
        }
    }
}
