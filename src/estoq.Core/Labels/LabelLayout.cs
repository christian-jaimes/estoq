namespace Estoq.Core.Labels;

/// <summary>A box on the sticker in millimetres from its top-left corner.</summary>
public sealed record LabelBox(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;
}

/// <summary>Text to draw in a box. The font height is in millimetres of the line (the renderer converts it to points).</summary>
public sealed record LabelText(string Text, LabelBox Box, double FontMm, bool Bold, LabelAlign Align = LabelAlign.Left);

/// <summary>Horizontal alignment of a text in its box.</summary>
public enum LabelAlign
{
    Left,
    Center,
    Right,
}

/// <summary>
/// Where everything goes on one sticker. One fixed generic layout for every printer, top to bottom: the product name in bold,
/// the Size, Color, SKU and Price lines, the barcode, and its digits centered underneath. It scales with the sticker size: on
/// small stickers the lines that matter least (SKU, then Color, then Size) are left out so the barcode keeps room to be read.
/// The renderer only draws these boxes, so the layout is tested without a printer.
/// </summary>
public sealed record LabelLayout(
    LabelSize Size,
    IReadOnlyList<LabelText> Texts,
    LabelBox? BarcodeBox,
    BarcodeModules? Barcode)
{
    /// <summary>Space between the sticker edge and the content, in millimetres.</summary>
    public const double Margin = 1.5;

    /// <summary>Quiet zone each side of the bars: a scanner needs about ten modules of white.</summary>
    public const int QuietModules = 10;

    /// <summary>The least height, in millimetres, that keeps bars scannable.</summary>
    public const double MinBarcodeHeight = 6;

    public static LabelLayout Build(LabelSize size, LabelData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var width = size.WidthMm - (2 * Margin);
        var height = size.HeightMm - (2 * Margin);

        var line = Math.Clamp(height * 0.10, 2.6, 3.8);
        var titleH = data.ProductName.Length > 0 ? line * 1.35 : 0;
        var digitsH = data.ShowBarcodeText ? line * 0.95 : 0;

        var barcode = BarcodeEncoder.For(data.BarcodeValue);
        var words = data.Words;
        var fields = new List<(string Text, int Rank)>();
        if (data.Size.Length > 0)
        {
            fields.Add(($"{words.Size} {data.Size}", 2));
        }

        if (data.Colour.Length > 0)
        {
            fields.Add(($"{words.Colour} {data.Colour}", 1));
        }

        if (data.Sku.Length > 0)
        {
            fields.Add(($"{words.Sku} {data.Sku}", 0));
        }

        if (data.PriceText.Length > 0)
        {
            fields.Add(($"{words.Price} {data.PriceText}", 3));
        }

        // Keep as many lines as leave the bars their minimum height; the least important go first (SKU, Color, Size).
        var fixedH = titleH + (barcode is null ? 0 : digitsH + MinBarcodeHeight);
        var room = (int)Math.Floor(Math.Max(0, height - fixedH) / line);
        var kept = fields.OrderByDescending(f => f.Rank).Take(room).Select(f => f.Rank).ToHashSet();
        var shown = fields.Where(f => kept.Contains(f.Rank)).ToList();

        var texts = new List<LabelText>();
        var y = Margin;
        if (titleH > 0)
        {
            texts.Add(new LabelText(data.ProductName, new LabelBox(Margin, y, width, titleH), titleH * 0.72, true));
            y += titleH;
        }

        foreach (var field in shown)
        {
            texts.Add(new LabelText(field.Text, new LabelBox(Margin, y, width, line), line * 0.78, false));
            y += line;
        }

        LabelBox? barcodeBox = null;
        if (barcode is not null)
        {
            var barcodeH = Math.Max(MinBarcodeHeight, size.HeightMm - Margin - y - digitsH);
            barcodeBox = new LabelBox(Margin, y, width, barcodeH);
            y += barcodeH;
            if (digitsH > 0)
            {
                texts.Add(new LabelText(data.BarcodeText, new LabelBox(Margin, y, width, digitsH), digitsH * 0.8, false, LabelAlign.Center));
            }
        }

        return new LabelLayout(size, texts, barcodeBox, barcode);
    }

    /// <summary>
    /// The width in millimetres of one barcode module so that the bars (with their quiet zones) fit the box, rounded down to
    /// a whole number of printer dots so the edges stay sharp. Never less than one dot.
    /// </summary>
    public static double ModuleWidthMm(BarcodeModules barcode, LabelBox box, double dotsPerInch)
    {
        ArgumentNullException.ThrowIfNull(barcode);
        ArgumentNullException.ThrowIfNull(box);
        var dotMm = 25.4 / Math.Max(1, dotsPerInch);
        var fit = box.Width / (barcode.Count + (2 * QuietModules));
        var dots = Math.Max(1, Math.Floor(fit / dotMm));
        return dots * dotMm;
    }
}
