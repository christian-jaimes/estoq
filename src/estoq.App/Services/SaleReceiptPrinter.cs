using System.Diagnostics;

namespace Estoq.App.Services;

/// <summary>
/// Prints the receipt of a saved sale. The point of sale calls it automatically after Confirm sale and again from Reprint receipt.
/// </summary>
public interface ISaleReceiptPrinter
{
    /// <summary>Prints (or re-prints) the receipt. False when nothing could be printed.</summary>
    Task<bool> PrintAsync(string saleNumber, string receiptText);
}

/// <summary>
/// Stand-in until receipt printing exists (docs/features/point-of-sale.md, Receipt; layout and printer are R2). It only writes
/// the receipt to the debug output. The back end replaces it with the real printer; nothing else changes.
/// </summary>
public sealed class StubSaleReceiptPrinter : ISaleReceiptPrinter
{
    public Task<bool> PrintAsync(string saleNumber, string receiptText)
    {
        Debug.WriteLine($"[receipt stub] sale {saleNumber}{Environment.NewLine}{receiptText}");
        return Task.FromResult(true);
    }
}
