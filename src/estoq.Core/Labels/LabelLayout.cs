namespace Estoq.Core.Labels;

/// <summary>A box on the sticker in millimetres from its top-left corner.</summary>
public sealed record LabelBox(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;
}

/// <summary>Text to draw in a box. The font height is in millimetres of the line (the renderer converts it to points).</summary>
public sealed record LabelText(string Text, LabelBox Box, double FontMm, bool Bold, bool RightAligned, bool Monospace = false);

/// <summary>
/// Where everything goes on one sticker. One fixed generic layout for every printer: name on top, variant, barcode, then
/// the barcode digits on the left and the price on the right. Everything scales with the sticker size, so 50 × 25,
/// 40 × 30, 60 × 40 and 40 × 20 mm all work. The renderer only draws these boxes, so the layout is tested without a printer.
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

    public static LabelLayout Build(LabelSize size, LabelData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var width = size.WidthMm - (2 * Margin);
        var height = size.HeightMm - (2 * Margin);
        var tall = size.HeightMm >= 30;

        // Rows as fractions of the usable height: name, variant, barcode, bottom line.
        var nameH = height * (tall ? 0.26 : 0.20);
        var variantH = height * (size.HeightMm < 25 ? 0.14 : 0.15);
        var bottomH = height * (size.HeightMm < 25 ? 0.26 : 0.22);
        var barcodeH = height - nameH - variantH - bottomH;

        var texts = new List<LabelText>();
        var y = Margin;
        var nameBox = new LabelBox(Margin, y, width, nameH);
        texts.Add(new LabelText(data.ProductName, nameBox, tall ? nameH / 2.1 : nameH * 0.85, true, false));
        y += nameH;

        if (data.VariantText.Length > 0)
        {
            texts.Add(new LabelText(data.VariantText, new LabelBox(Margin, y, width, variantH), variantH * 0.72, false, false));
        }

        y += variantH;

        var barcode = BarcodeEncoder.For(data.BarcodeValue);
        LabelBox? barcodeBox = null;
        if (barcode is not null)
        {
            barcodeBox = new LabelBox(Margin, y, width, barcodeH);
        }

        y += barcodeH;

        // Bottom line: digits under the bars on the left, price on the right (larger, bold).
        var priceW = width * 0.46;
        texts.Add(new LabelText(data.BarcodeText, new LabelBox(Margin, y, width - priceW, bottomH), bottomH * 0.62, false, false, Monospace: true));
        if (data.PriceText.Length > 0)
        {
            texts.Add(new LabelText(data.PriceText, new LabelBox(Margin + width - priceW, y, priceW, bottomH), bottomH * 0.9, true, true));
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
