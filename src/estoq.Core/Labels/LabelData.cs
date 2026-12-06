namespace Estoq.Core.Labels;

/// <summary>The words printed before each value on the sticker, in the store language ("Size:", "Color:", "SKU:", "Price:").</summary>
public sealed record LabelCaptions(string Size, string Colour, string Sku, string Price)
{
    public static LabelCaptions English { get; } = new("Size:", "Color:", "SKU:", "Price:");
}

/// <summary>
/// What one sticker shows (docs/features/label-printing.md): the product name, then Size, Color, SKU and Price lines, then the
/// internal barcode with its digits centered underneath. The supplier barcode is never printed.
/// </summary>
/// <param name="Size">The size, or empty for a one-size item (the line is left out).</param>
/// <param name="Colour">The colour, or empty (the line is left out).</param>
/// <param name="Barcode">The barcode to print (EAN-13 draws as EAN-13, anything else as Code 128). When it is empty the fallback, else the SKU, is used.</param>
/// <param name="ShowBarcodeText">Print the digits under the bars.</param>
/// <param name="BarcodeFallback">The value to encode when <paramref name="Barcode"/> is empty (the SKU when the store prints SKU barcodes, even if the SKU line is hidden).</param>
public sealed record LabelData(string ProductName, string Size, string Colour, string Sku, string Barcode, string PriceText, LabelCaptions? Captions = null, bool ShowBarcodeText = true, string BarcodeFallback = "")
{
    public LabelCaptions Words => Captions ?? LabelCaptions.English;

    /// <summary>The text the barcode encodes: the internal barcode, else the SKU.</summary>
    public string BarcodeValue => Barcode.Trim().Length > 0 ? Barcode.Trim() : BarcodeFallback.Trim().Length > 0 ? BarcodeFallback.Trim() : Sku.Trim();

    /// <summary>The digits or characters printed under the bars.</summary>
    public string BarcodeText => BarcodeValue;
}

/// <summary>A label and how many stickers of it to print.</summary>
public sealed record LabelJob(LabelData Label, int Copies);

/// <summary>How many stickers a variant gets.</summary>
public static class LabelCopies
{
    /// <summary>The most stickers one variant can print in one go, so a typo or a huge stock count cannot waste a whole roll.</summary>
    public const int Max = 200;

    /// <summary>One sticker per physical unit received; a variant with no quantity gets one.</summary>
    public static int ForUnits(int units) => Math.Clamp(units, 1, Max);
}
