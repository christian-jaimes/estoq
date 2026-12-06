namespace Estoq.Core.Labels;

/// <summary>Where and on what stickers labels print. Set by owners and managers in Settings > Store.</summary>
/// <param name="PrinterName">The Windows printer name. Empty means the Windows default printer.</param>
/// <param name="Size">The sticker size.</param>
/// <param name="AutoPrint">Print labels automatically after products are added. It only happens once a label printer is chosen.</param>
public sealed record LabelPrinterSettings(string PrinterName, LabelSize Size, bool AutoPrint)
{
    public const string PrinterKey = "LabelPrinter";
    public const string SizeKey = "LabelSize";
    public const string AutoPrintKey = "LabelAutoPrint";

    /// <summary>No printer chosen, 50 by 25 mm, automatic printing on (it waits for a printer to be chosen).</summary>
    public static LabelPrinterSettings Default { get; } = new(string.Empty, LabelSize.Default, true);

    public bool UsesDefaultPrinter => string.IsNullOrWhiteSpace(PrinterName);

    /// <summary>
    /// Automatic printing needs a printer chosen on purpose: the Windows default printer is often the receipt printer
    /// or an office printer, and stickers must not go there by surprise.
    /// </summary>
    public bool ShouldAutoPrint => AutoPrint && !UsesDefaultPrinter;

    /// <summary>Flat field map used to audit changes.</summary>
    public IReadOnlyDictionary<string, string> ToFields() => new Dictionary<string, string>
    {
        [PrinterKey] = PrinterName.Trim(),
        [SizeKey] = Size.Key,
        [AutoPrintKey] = AutoPrint ? "On" : "Off",
    };
}
