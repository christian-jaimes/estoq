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
    /// Until a real printer exists: lays the receipt out for 80 mm and 58 mm paper, saves it as a text file (plus the raw
    /// ESC/POS bytes) in %TEMP%\estoq-receipts and opens the text so it can be looked at. Debug output does not exist in a
    /// Release build, so a file is the reliable way to see it. The back end replaces this with a real printer.
    /// </summary>
    public Task<bool> PrintAsync(ReceiptData receipt)
    {
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "estoq-receipts");
            Directory.CreateDirectory(folder);
            var stamp = $"{receipt.ReceiptNumber}-{DateTime.Now:HHmmss}{(receipt.IsReprint ? "-reprint" : string.Empty)}";

            var text = string.Join(
                Environment.NewLine + Environment.NewLine,
                $"=== 80 mm (48 columns) ==={Environment.NewLine}{_renderer.RenderText(receipt, ReceiptWidth.Mm80)}",
                $"=== 58 mm (32 columns) ==={Environment.NewLine}{_renderer.RenderText(receipt, ReceiptWidth.Mm58)}");
            var textPath = Path.Combine(folder, $"receipt-{stamp}.txt");
            File.WriteAllText(textPath, text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            File.WriteAllBytes(Path.Combine(folder, $"receipt-{stamp}-80mm.escpos"), _renderer.RenderEscPos(receipt, ReceiptWidth.Mm80));
            Process.Start(new ProcessStartInfo(textPath) { UseShellExecute = true });
            Debug.WriteLine($"[receipt stub] saved {textPath}");
            return Task.FromResult(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return Task.FromResult(false);
        }
    }
}
