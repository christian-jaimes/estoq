namespace Estoq.Core.Labels;

/// <summary>
/// What one sticker shows (docs/features/label-printing.md): the product name, the variant (size and colour, in the store
/// language), the price in the default currency and the variant's internal barcode. The supplier barcode is never printed.
/// </summary>
/// <param name="Barcode">The internal barcode (EAN-13). When it is missing the SKU is printed as a Code 128 barcode.</param>
public sealed record LabelData(string ProductName, string VariantText, string Sku, string Barcode, string PriceText)
{
    /// <summary>The text the barcode encodes: the internal barcode, else the SKU.</summary>
    public string BarcodeValue => Barcode.Trim().Length > 0 ? Barcode.Trim() : Sku.Trim();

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
