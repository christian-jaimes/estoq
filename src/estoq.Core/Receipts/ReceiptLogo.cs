namespace Estoq.Core.Receipts;

/// <summary>
/// A store logo as a black-and-white raster for a thermal printer (1 bit per dot, 8 dots per byte, most significant bit left).
/// The app decodes the logo file to grey pixels; <see cref="FromGrayscale"/> scales it to the paper and dithers it.
/// </summary>
public sealed class ReceiptLogo
{
    /// <summary>The tallest logo printed, in dots; taller images are scaled down.</summary>
    public const int MaxHeight = 160;

    private ReceiptLogo(int width, int height, byte[] data)
    {
        Width = width;
        Height = height;
        Data = data;
    }

    /// <summary>Width in dots, always a multiple of 8.</summary>
    public int Width { get; }

    public int Height { get; }

    /// <summary>Packed rows, <c>Width / 8</c> bytes per row; a set bit is a black dot.</summary>
    public byte[] Data { get; }

    public int BytesPerRow => Width / 8;

    public bool IsBlack(int x, int y) => (Data[(y * BytesPerRow) + (x / 8)] & (0x80 >> (x % 8))) != 0;

    /// <summary>
    /// Scales a grey image (0 black, 255 white; transparent areas already flattened to white) down to fit the paper and
    /// dithers it. Never scales up. Returns null for an empty image.
    /// </summary>
    public static ReceiptLogo? FromGrayscale(int width, int height, byte[] gray, ReceiptWidth paper)
    {
        ArgumentNullException.ThrowIfNull(gray);
        if (width <= 0 || height <= 0 || gray.Length < width * height)
        {
            return null;
        }

        var scale = Math.Min(1.0, Math.Min((double)paper.Dots() / width, (double)MaxHeight / height));
        var targetWidth = Math.Max(1, (int)Math.Round(width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(height * scale));
        var packedWidth = (targetWidth + 7) / 8 * 8;

        // Box average per target pixel, then Floyd-Steinberg error diffusion.
        var level = new double[packedWidth * targetHeight];
        Array.Fill(level, 255.0);
        for (var y = 0; y < targetHeight; y++)
        {
            var y0 = y * height / targetHeight;
            var y1 = Math.Max(y0 + 1, (y + 1) * height / targetHeight);
            for (var x = 0; x < targetWidth; x++)
            {
                var x0 = x * width / targetWidth;
                var x1 = Math.Max(x0 + 1, (x + 1) * width / targetWidth);
                double sum = 0;
                for (var yy = y0; yy < y1; yy++)
                {
                    for (var xx = x0; xx < x1; xx++)
                    {
                        sum += gray[(yy * width) + xx];
                    }
                }

                level[(y * packedWidth) + x] = sum / ((y1 - y0) * (x1 - x0));
            }
        }

        var bytesPerRow = packedWidth / 8;
        var data = new byte[bytesPerRow * targetHeight];
        for (var y = 0; y < targetHeight; y++)
        {
            for (var x = 0; x < packedWidth; x++)
            {
                var index = (y * packedWidth) + x;
                var old = level[index];
                var black = old < 128.0;
                var error = old - (black ? 0.0 : 255.0);
                if (black)
                {
                    data[(y * bytesPerRow) + (x / 8)] |= (byte)(0x80 >> (x % 8));
                }

                Spread(level, packedWidth, targetHeight, x + 1, y, error * 7 / 16);
                Spread(level, packedWidth, targetHeight, x - 1, y + 1, error * 3 / 16);
                Spread(level, packedWidth, targetHeight, x, y + 1, error * 5 / 16);
                Spread(level, packedWidth, targetHeight, x + 1, y + 1, error * 1 / 16);
            }
        }

        return new ReceiptLogo(packedWidth, targetHeight, data);
    }

    private static void Spread(double[] level, int width, int height, int x, int y, double amount)
    {
        if (x >= 0 && x < width && y < height)
        {
            level[(y * width) + x] += amount;
        }
    }
}
