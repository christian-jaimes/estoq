using System.Globalization;

namespace Estoq.Core.Products;

/// <summary>
/// The barcodes of a product and its variants (docs/features/barcodes.md). A product has one main barcode: its supplier barcode when it has one,
/// otherwise a generated EAN-13 that starts with 295. A variant's barcode is the main barcode followed by its three-digit number, so the main
/// barcode of the product is always the variant barcode without its last three digits.
/// </summary>
public static class ProductBarcode
{
    /// <summary>Start of every generated main barcode, so they are easy to recognise and never clash with the store-use range of old variant barcodes.</summary>
    public const string GeneratedPrefix = "295";

    /// <summary>Digits of the variant number added to the main barcode.</summary>
    public const int VariantDigits = 3;

    /// <summary>Most variants one product can have (001 to 999).</summary>
    public const int MaxVariants = 999;

    public const long MaxSequence = 999_999_999;

    /// <summary>The generated main barcode of the product with this number: "295", nine digits, then the EAN-13 check digit.</summary>
    public static string Generate(long productNumber)
    {
        if (productNumber is < 0 or > MaxSequence)
        {
            throw new ArgumentOutOfRangeException(nameof(productNumber), productNumber, "The product number must fit in nine digits.");
        }

        var twelve = GeneratedPrefix + productNumber.ToString("D9", CultureInfo.InvariantCulture);
        return twelve + InternalBarcode.CheckDigit(twelve);
    }

    /// <summary>A supplier barcode can be a main barcode when it is 8 to 14 digits (EAN-8, UPC-A, EAN-13, ITF-14).</summary>
    public static bool CanBeMain(string? barcode) =>
        barcode is { Length: >= 8 and <= 14 } && barcode.All(char.IsAsciiDigit);

    /// <summary>The main barcode a new product gets: its supplier barcode when usable, else the generated one.</summary>
    public static string MainFor(string? supplierBarcode, long productNumber) =>
        CanBeMain(supplierBarcode?.Trim()) ? supplierBarcode!.Trim() : Generate(productNumber);

    /// <summary>The barcode of the variant with this number (1 to 999) of a product: <c>5032227011632</c> and 2 give <c>5032227011632002</c>.</summary>
    public static string ForVariant(string mainBarcode, int number)
    {
        if (number is < 1 or > MaxVariants)
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A product has 1 to 999 variants.");
        }

        return mainBarcode + number.ToString("D3", CultureInfo.InvariantCulture);
    }

    /// <summary>The main barcode behind a variant barcode (all digits, at least 8 + 3), or an empty string when there is none.</summary>
    public static string MainOf(string? variantBarcode) =>
        variantBarcode is { Length: >= 8 + VariantDigits } && variantBarcode.All(char.IsAsciiDigit)
            ? variantBarcode[..^VariantDigits]
            : string.Empty;

    /// <summary>The variant number at the end of a variant barcode, or 0 when it has none.</summary>
    public static int NumberOf(string? variantBarcode) =>
        MainOf(variantBarcode).Length > 0 && int.TryParse(variantBarcode![^VariantDigits..], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : 0;

    /// <summary>The number the next variant of a product gets: one more than the highest number its variants have.</summary>
    public static int NextNumber(IEnumerable<string?> existingVariantBarcodes) =>
        existingVariantBarcodes.Select(NumberOf).DefaultIfEmpty(0).Max() + 1;

    /// <summary>True for the old internal barcode of the variant with this identifier: the EAN-13 from the store-use range built from that identifier.</summary>
    public static bool IsLegacy(string? barcode, long variantId) =>
        barcode is { Length: 13 } && variantId is >= 0 and <= InternalBarcode.MaxSequence && barcode == InternalBarcode.FromSequence(variantId);
}
