namespace Estoq.Core.Receipts;

/// <summary>Where and on what paper receipts print. Set by owners and managers in Settings > Store.</summary>
/// <param name="PrinterName">The Windows printer name. Empty means the Windows default printer.</param>
public sealed record ReceiptPrinterSettings(string PrinterName, ReceiptWidth Paper)
{
    public const string PrinterKey = "ReceiptPrinter";
    public const string PaperKey = "ReceiptPaper";

    /// <summary>The Windows default printer on 80 mm paper.</summary>
    public static ReceiptPrinterSettings Default { get; } = new(string.Empty, ReceiptWidth.Mm80);

    public bool UsesDefaultPrinter => string.IsNullOrWhiteSpace(PrinterName);

    /// <summary>Millimetres of the paper, for display and audit.</summary>
    public static int Millimetres(ReceiptWidth paper) => paper == ReceiptWidth.Mm58 ? 58 : 80;

    /// <summary>Flat field map used to audit changes.</summary>
    public IReadOnlyDictionary<string, string> ToFields() => new Dictionary<string, string>
    {
        [PrinterKey] = PrinterName.Trim(),
        [PaperKey] = Millimetres(Paper).ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
