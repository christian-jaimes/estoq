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
/// Where everything goes on one sticker. One fixed generic layout for every printer, top to bottom: the product name in bold and
/// centered, then two columns (Size and Color on the left, SKU and Price on the right), then the barcode with its digits centered
/// underneath. It scales with the sticker size: on small stickers the lines that matter least (SKU, then Color, then Size) are left
/// out so the barcode keeps room to be read.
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

    /// <summary>The tallest the bars get, in millimetres, so a tall sticker keeps its content centered rather than stretched.</summary>
    public const double MaxBarcodeHeight = 14;

    /// <summary>Space between the variant text and the price on the info line, in millimetres.</summary>
    public const double ColumnGap = 2;

    public static LabelLayout Build(LabelSize size, LabelData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var width = size.WidthMm - (2 * Margin);
        var height = size.HeightMm - (2 * Margin);

        var line = Math.Clamp(height * 0.10, 2.6, 3.8);
        var titleH = data.ProductName.Length > 0 ? line * 1.35 : 0;
        var digitsH = data.ShowBarcodeText ? line * 0.95 : 0;

        var barcode = BarcodeEncoder.For(data.BarcodeValue);

        // One line above the bars: Size and Color at the left bar edge, Price at the right bar edge (values only, no captions).
        var variant = string.Join("  ", new[] { data.Size, data.Colour }.Where(v => v.Length > 0));
        var price = data.PriceText;
        var infoH = variant.Length + price.Length > 0 ? line : 0;

        // Drop the info line when the barcode would fall under its minimum height.
        var fixedH = titleH + (barcode is null ? 0 : digitsH + MinBarcodeHeight);
        if (infoH > 0 && height - fixedH < infoH)
        {
            infoH = 0;
        }

        // The barcode takes the room that is left, up to a cap; the whole block is then centered top to bottom.
        var barcodeH = 0.0;
        if (barcode is not null)
        {
            barcodeH = Math.Clamp(height - titleH - infoH - digitsH, MinBarcodeHeight, MaxBarcodeHeight);
        }

        var blockH = titleH + infoH + (barcode is null ? 0 : barcodeH + digitsH);
        var y = Margin + (Math.Max(0, height - blockH) / 2);
        var texts = new List<LabelText>();
        if (titleH > 0)
        {
            texts.Add(new LabelText(data.ProductName, new LabelBox(Margin, y, width, titleH), titleH * 0.72, true, LabelAlign.Center));
            y += titleH;
        }

        if (infoH > 0)
        {
            // Stay inside the bars: inset by the quiet zone, using the module width the printer rounds to at 203 dpi.
            var inset = 0.0;
            if (barcode is not null)
            {
                var module = ModuleWidthMm(barcode, new LabelBox(Margin, 0, width, 0), 203);
                inset = Math.Max(0, (width - (barcode.Count * module)) / 2);
            }

            var textW = width - (2 * inset);
            if (variant.Length > 0 && price.Length > 0)
            {
                var half = (textW - ColumnGap) / 2;
                texts.Add(new LabelText(variant, new LabelBox(Margin + inset, y, half, infoH), line * 0.78, false));
                texts.Add(new LabelText(price, new LabelBox(Margin + inset + half + ColumnGap, y, half, infoH), line * 0.78, false, LabelAlign.Right));
            }
            else
            {
                texts.Add(new LabelText(variant.Length > 0 ? variant : price, new LabelBox(Margin + inset, y, textW, infoH), line * 0.78, false, variant.Length > 0 ? LabelAlign.Left : LabelAlign.Right));
            }

            y += infoH;
        }

        LabelBox? barcodeBox = null;
        if (barcode is not null)
        {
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
