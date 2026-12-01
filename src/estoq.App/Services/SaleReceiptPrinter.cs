using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Estoq.Core.Receipts;
using Windows.Storage;

namespace Estoq.App.Services;

/// <summary>
/// Prints the receipt of a sale (docs/features/receipts.md). The point of sale calls it automatically after Confirm sale and
/// from Reprint receipt; the Sales page calls it from Print receipt. It never shows a dialog.
/// </summary>
public interface ISaleReceiptPrinter
{
    /// <summary>Prints (or re-prints) the receipt. False when nothing could be printed.</summary>
    Task<bool> PrintAsync(ReceiptData receipt);
}

/// <summary>
/// Sends the receipt to the Windows printer as raw ESC/POS, which nearly every 58 mm and 80 mm thermal printer understands
/// whatever its driver: the Windows default printer, or the one named in the local setting <c>receipt_printer</c>. The paper
/// width comes from the local setting <c>receipt_paper_mm</c> (58 or 80, default 80). Both settings get a screen with the
/// back end. Virtual printers (PDF, XPS, OneNote, Fax) are skipped, since they cannot read ESC/POS.
/// </summary>
public sealed class WindowsReceiptPrinter : ISaleReceiptPrinter
{
    private const string PrinterSetting = "receipt_printer";
    private const string PaperSetting = "receipt_paper_mm";
    private static readonly string[] VirtualPrinters = ["pdf", "xps", "onenote", "fax", "document writer"];

    private readonly ISaleReceiptRenderer _renderer;

    public WindowsReceiptPrinter(ISaleReceiptRenderer renderer) => _renderer = renderer;

    public Task<bool> PrintAsync(ReceiptData receipt)
    {
        var bytes = _renderer.RenderEscPos(receipt, PaperWidth());
        var name = ConfiguredPrinter() ?? DefaultPrinter();
        var title = $"estoq receipt {receipt.ReceiptNumber}";
        return Task.Run(() => name is not null && !IsVirtual(name) && SendRaw(name, title, bytes));
    }

    private static ReceiptWidth PaperWidth()
    {
        try
        {
            var value = ApplicationData.Current.LocalSettings.Values[PaperSetting];
            return value is 58 or "58" ? ReceiptWidth.Mm58 : ReceiptWidth.Mm80;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            return ReceiptWidth.Mm80;
        }
    }

    private static string? ConfiguredPrinter()
    {
        try
        {
            var name = ApplicationData.Current.LocalSettings.Values[PrinterSetting] as string;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            return null;
        }
    }

    private static bool IsVirtual(string name) =>
        VirtualPrinters.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static string? DefaultPrinter()
    {
        var length = 0;
        GetDefaultPrinter(null, ref length);
        if (length <= 1)
        {
            return null;
        }

        var builder = new System.Text.StringBuilder(length);
        return GetDefaultPrinter(builder, ref length) ? builder.ToString() : null;
    }

    private static bool SendRaw(string printer, string title, byte[] bytes)
    {
        if (!OpenPrinter(printer, out var handle, IntPtr.Zero))
        {
            return false;
        }

        try
        {
            var document = new DocInfo { Name = title, Datatype = "RAW" };
            if (StartDocPrinter(handle, 1, ref document) == 0)
            {
                return false;
            }

            try
            {
                if (!StartPagePrinter(handle))
                {
                    return false;
                }

                var written = WritePrinter(handle, bytes, bytes.Length, out var count) && count == bytes.Length;
                EndPagePrinter(handle);
                return written;
            }
            finally
            {
                EndDocPrinter(handle);
            }
        }
        catch (Win32Exception ex)
        {
            Debug.WriteLine($"[receipt printer] {ex.Message}");
            return false;
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string Name;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? OutputFile;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string Datatype;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDocPrinter(IntPtr handle, int level, ref DocInfo document);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr handle);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr handle);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr handle);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr handle, byte[] data, int length, out int written);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDefaultPrinter(System.Text.StringBuilder? name, ref int length);
}
