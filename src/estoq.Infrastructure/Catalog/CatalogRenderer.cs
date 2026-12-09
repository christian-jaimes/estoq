using Estoq.Core.Catalog;
using SkiaSharp;

namespace Estoq.Infrastructure.Catalog;

/// <summary>Makes the files that go into the catalog.</summary>
public interface ICatalogRenderer
{
    /// <summary>A JPG copy of a stored picture (pictures are kept as WebP, which many phones and chat apps handle poorly).</summary>
    byte[] RenderJpeg(string imagePath);

    /// <summary>One A4 PDF sheet per product: first picture, name, brand, type, description and a table of variants with prices. Public information only.</summary>
    byte[] RenderSheet(CatalogSnapshot snapshot, CatalogProduct product, string? mainImagePath);
}

public sealed class SkiaCatalogRenderer : ICatalogRenderer
{
    private const float PageWidth = 595f;
    private const float PageHeight = 842f;
    private const float Margin = 52f;
    private const int JpegQuality = 88;

    public byte[] RenderJpeg(string imagePath)
    {
        using var source = SKBitmap.Decode(imagePath) ?? throw new InvalidDataException("The image could not be read.");
        // JPG has no transparency: flatten onto white so a transparent picture does not turn black.
        using var flat = new SKBitmap(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(source, 0, 0);
        }

        using var image = SKImage.FromBitmap(flat);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality) ?? throw new InvalidDataException("The image could not be encoded.");
        return data.ToArray();
    }

    public byte[] RenderSheet(CatalogSnapshot snapshot, CatalogProduct product, string? mainImagePath)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(product);
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        using (var regular = SKTypeface.FromFamilyName(null, SKFontStyle.Normal))
        using (var bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold))
        using (var body = new SKFont(regular, 12))
        using (var small = new SKFont(regular, 10))
        using (var heading = new SKFont(bold, 22))
        using (var label = new SKFont(bold, 12))
        using (var ink = new SKPaint { Color = new SKColor(0x1F, 0x1C, 0x18), IsAntialias = true })
        using (var muted = new SKPaint { Color = new SKColor(0x6B, 0x66, 0x5E), IsAntialias = true })
        using (var rule = new SKPaint { Color = new SKColor(0xDD, 0xD8, 0xCF), StrokeWidth = 0.75f })
        {
            var sheet = new Sheet(document);
            sheet.NewPage();
            var width = PageWidth - (2 * Margin);

            sheet.Canvas.DrawText(snapshot.StoreName, Margin, sheet.Y, small, muted);
            sheet.Y += 40;
            foreach (var line in Wrap(product.Name, heading, width))
            {
                sheet.Canvas.DrawText(line, Margin, sheet.Y, heading, ink);
                sheet.Y += 32;
            }

            sheet.Y += 4;
            sheet.Canvas.DrawText($"{snapshot.Labels.Brand}: {product.Brand}     {snapshot.Labels.Type}: {product.TypeName}", Margin, sheet.Y, body, muted);
            sheet.Y += 34;

            if (mainImagePath is not null && SKBitmap.Decode(mainImagePath) is { } bitmap)
            {
                using (bitmap)
                {
                    const float box = 330f;
                    var scale = Math.Min(width / bitmap.Width, box / bitmap.Height);
                    var drawWidth = bitmap.Width * scale;
                    var drawHeight = bitmap.Height * scale;
                    var left = Margin + ((width - drawWidth) / 2);
                    using var image = SKImage.FromBitmap(bitmap);
                    sheet.Canvas.DrawImage(image, new SKRect(left, sheet.Y, left + drawWidth, sheet.Y + drawHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    sheet.Y += drawHeight + 36;
                }
            }

            if (!string.IsNullOrWhiteSpace(product.Description))
            {
                sheet.Canvas.DrawText(snapshot.Labels.Description, Margin, sheet.Y, label, ink);
                sheet.Y += 22;
                foreach (var line in Wrap(product.Description, body, width))
                {
                    sheet.Ensure(20);
                    sheet.Canvas.DrawText(line, Margin, sheet.Y, body, ink);
                    sheet.Y += 20;
                }

                sheet.Y += 20;
            }

            // Variants table: roomy rows with a rule under each, so nothing touches the text.
            sheet.Ensure(90);
            sheet.Y += 8;
            sheet.Canvas.DrawText(snapshot.Labels.Variants, Margin, sheet.Y, label, ink);
            sheet.Y += 14;
            sheet.Canvas.DrawLine(Margin, sheet.Y, PageWidth - Margin, sheet.Y, rule);
            sheet.Y += 26;
            var columns = new[] { Margin, Margin + 120, Margin + 190 };
            sheet.Canvas.DrawText(snapshot.Labels.Colour, columns[0], sheet.Y, label, muted);
            sheet.Canvas.DrawText(snapshot.Labels.Size, columns[1], sheet.Y, label, muted);
            sheet.Canvas.DrawText(snapshot.Labels.Price, columns[2], sheet.Y, label, muted);
            sheet.Y += 14;
            sheet.Canvas.DrawLine(Margin, sheet.Y, PageWidth - Margin, sheet.Y, rule);
            foreach (var variant in product.Variants)
            {
                var priceLines = PackPrices(CatalogPrices.Lines(variant.BasePrice, snapshot.BaseCurrency, snapshot.Currencies, snapshot.RatesPerBase), body, PageWidth - Margin - columns[2]);
                var rowHeight = 22 + ((priceLines.Count - 1) * 18) + 14;
                sheet.Ensure(rowHeight);
                var baseline = sheet.Y + 22;
                sheet.Canvas.DrawText(variant.Colour ?? "-", columns[0], baseline, body, ink);
                sheet.Canvas.DrawText(variant.Size ?? "-", columns[1], baseline, body, ink);
                for (var i = 0; i < priceLines.Count; i++)
                {
                    sheet.Canvas.DrawText(priceLines[i], columns[2], baseline + (i * 18), body, ink);
                }

                sheet.Y += rowHeight;
                sheet.Canvas.DrawLine(Margin, sheet.Y, PageWidth - Margin, sheet.Y, rule);
            }

            sheet.Finish();
            document.Close();
        }

        return stream.ToArray();
    }

    // Packs whole prices ("USD 20.00") onto lines, separated by a dot, never splitting a price in the middle.
    private static List<string> PackPrices(IReadOnlyList<string> prices, SKFont font, float maxWidth)
    {
        const string Separator = "  ·  ";
        var lines = new List<string>();
        var current = string.Empty;
        foreach (var price in prices)
        {
            var candidate = current.Length == 0 ? price : current + Separator + price;
            if (current.Length > 0 && font.MeasureText(candidate) > maxWidth)
            {
                lines.Add(current);
                current = price;
            }
            else
            {
                current = candidate;
            }
        }

        lines.Add(current);
        return lines;
    }

    // Greedy word wrap by measured width; a single word wider than the line is left as it is.
    private static List<string> Wrap(string text, SKFont font, float maxWidth)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            var current = string.Empty;
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (current.Length > 0 && font.MeasureText(candidate) > maxWidth)
                {
                    lines.Add(current);
                    current = word;
                }
                else
                {
                    current = candidate;
                }
            }

            lines.Add(current);
        }

        return lines;
    }

    // Page bookkeeping: the canvas of the current page and the next free line; a new page starts when the next row would not fit.
    private sealed class Sheet(SKDocument document)
    {
        private bool _open;

        public SKCanvas Canvas { get; private set; } = null!;

        public float Y { get; set; }

        public void NewPage()
        {
            Finish();
            Canvas = document.BeginPage(PageWidth, PageHeight);
            _open = true;
            Y = Margin + 10;
        }

        public void Ensure(float height)
        {
            if (Y + height > PageHeight - Margin)
            {
                NewPage();
            }
        }

        public void Finish()
        {
            if (_open)
            {
                document.EndPage();
                _open = false;
            }
        }
    }
}
