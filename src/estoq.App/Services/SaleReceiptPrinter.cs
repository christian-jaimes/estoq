using System.Diagnostics;
using Estoq.Core.Receipts;

namespace Estoq.App.Services;

/// <summary>
/// Prints the receipt of a saved sale. The point of sale calls it automatically after Confirm sale and again from Reprint receipt.
/// </summary>
public interface ISaleReceiptPrinter
{
    /// <summary>Prints (or re-prints) the receipt. False when nothing could be printed.</summary>
    Task<bool> PrintAsync(string saleNumber, string receiptText);

    /// <summary>Prints the universal receipt (docs/features/receipts.md). False when nothing could be printed.</summary>
    Task<bool> PrintAsync(ReceiptData receipt);
}

/// <summary>
/// Stand-in until receipt printing exists (docs/features/point-of-sale.md, Receipt; layout and printer are R2). It only writes
/// the receipt to the debug output. The back end replaces it with the real printer; nothing else changes.
/// </summary>
public sealed class StubSaleReceiptPrinter : ISaleReceiptPrinter
{
    private readonly ISaleReceiptRenderer _renderer;

    public StubSaleReceiptPrinter(ISaleReceiptRenderer renderer) => _renderer = renderer;

    public Task<bool> PrintAsync(string saleNumber, string receiptText)
    {
        Debug.WriteLine($"[receipt stub] sale {saleNumber}{Environment.NewLine}{receiptText}");
        return Task.FromResult(true);
    }

    /// <summary>
    /// Lays the receipt out for 80 mm paper and writes the text to the debug output. The back end sends
    /// <see cref="ISaleReceiptRenderer.RenderEscPos"/> to the real printer, at the width the owner picks, instead.
    /// </summary>
    public Task<bool> PrintAsync(ReceiptData receipt)
    {
        Debug.WriteLine($"[receipt stub] sale {receipt.ReceiptNumber}{Environment.NewLine}{_renderer.RenderText(receipt, ReceiptWidth.Mm80)}");
        return Task.FromResult(true);
    }
}
