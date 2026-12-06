using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Drawing.Text;
using Estoq.Core.Labels;

namespace Estoq.App.Services;

/// <summary>What happened to a print request.</summary>
public enum LabelPrintResult
{
    /// <summary>Sent to the printer (it may still be warming up or out of stickers; Windows reports that in its queue).</summary>
    Printed,

    /// <summary>No usable printer: none chosen and no Windows default, or only a virtual one (PDF, XPS, OneNote, Fax).</summary>
    NoPrinter,

    /// <summary>Windows or the driver refused the job.</summary>
    Failed,
}

/// <summary>
/// Prints product labels (docs/features/label-printing.md). Product creation calls it automatically when the store has chosen
/// a label printer; Inventory calls it from Print label. It never shows a dialog.
/// </summary>
public interface ILabelPrinter
{
    /// <summary>The label printer settings, as saved in Settings > Store.</summary>
    LabelPrinterSettings Settings { get; }

    /// <summary>Prints every job, one sticker per copy, in order.</summary>
    Task<LabelPrintResult> PrintAsync(IReadOnlyList<LabelJob> jobs);
}

/// <summary>
/// Draws each sticker as a small page and prints it through the Windows print driver, so any thermal label printer with a
/// Windows driver works (Zebra, TSC, Brother, Dymo, Xprinter, Munbyn, Rollo and the generic "Generic / Text Only" ones)
/// without knowing its own language (ZPL, TSPL, EPL). The page is the sticker size chosen in Settings > Store; when the driver
/// lists a matching paper size that one is used, otherwise a custom size is sent. Virtual printers (PDF, XPS, OneNote,
/// Fax) are skipped so a mis-set default printer never swallows labels.
/// </summary>
public sealed class WindowsLabelPrinter : ILabelPrinter
{
    private const double MmPerInch = 25.4;
    private const string SansFamily = "Arial";
    private const string MonoFamily = "Courier New";

    private readonly ISettingsService _settings;

    public WindowsLabelPrinter(ISettingsService settings) => _settings = settings;

    public LabelPrinterSettings Settings => _settings.GetLabelPrinter();

    public Task<LabelPrintResult> PrintAsync(IReadOnlyList<LabelJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var choice = _settings.GetLabelPrinter();
        var layouts = new List<LabelLayout>();
        foreach (var job in jobs)
        {
            var layout = LabelLayout.Build(choice.Size, job.Label);
            for (var copy = 0; copy < Math.Clamp(job.Copies, 0, LabelCopies.Max); copy++)
            {
                layouts.Add(layout);
            }
        }

        if (layouts.Count == 0)
        {
            return Task.FromResult(LabelPrintResult.Printed);
        }

        return Task.Run(() => Print(choice, layouts));
    }

    private static LabelPrintResult Print(LabelPrinterSettings choice, List<LabelLayout> layouts)
    {
        try
        {
            using var document = new PrintDocument();
            var name = choice.UsesDefaultPrinter ? document.PrinterSettings.PrinterName : choice.PrinterName.Trim();
            if (string.IsNullOrWhiteSpace(name) || PrinterCatalog.IsVirtual(name))
            {
                return LabelPrintResult.NoPrinter;
            }

            document.PrinterSettings.PrinterName = name;
            if (!document.PrinterSettings.IsValid)
            {
                return LabelPrintResult.NoPrinter;
            }

            document.DocumentName = "estoq labels";
            document.PrintController = new StandardPrintController();
            document.OriginAtMargins = false;
            document.DefaultPageSettings.Landscape = false;
            document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            document.DefaultPageSettings.PaperSize = PaperFor(document.PrinterSettings, choice.Size);

            var index = 0;
            document.PrintPage += (_, e) =>
            {
                if (e.Graphics is { } graphics)
                {
                    Draw(graphics, layouts[index]);
                }

                index++;
                e.HasMorePages = index < layouts.Count;
            };

            document.Print();
            return LabelPrintResult.Printed;
        }
        catch (Exception ex) when (ex is InvalidPrinterException or Win32Exception or InvalidOperationException or ArgumentException)
        {
            Debug.WriteLine($"[label printer] {ex.Message}");
            return LabelPrintResult.Failed;
        }
    }

    /// <summary>The driver's own paper size when one matches the sticker (within 1 mm), else a custom size in hundredths of an inch.</summary>
    private static PaperSize PaperFor(PrinterSettings printer, LabelSize size)
    {
        var width = (int)Math.Round(size.WidthMm / MmPerInch * 100);
        var height = (int)Math.Round(size.HeightMm / MmPerInch * 100);
        var tolerance = (int)Math.Ceiling(100 / MmPerInch);
        foreach (PaperSize paper in printer.PaperSizes)
        {
            if (Math.Abs(paper.Width - width) <= tolerance && Math.Abs(paper.Height - height) <= tolerance)
            {
                return paper;
            }
        }

        return new PaperSize("estoq label", width, height);
    }

    // The printer page is in hundredths of an inch (GraphicsUnit.Display), so millimetres convert with this factor.
    private static float Units(double millimetres) => (float)(millimetres / MmPerInch * 100);

    private static void Draw(Graphics graphics, LabelLayout layout)
    {
        graphics.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
        graphics.SmoothingMode = SmoothingMode.None;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;

        foreach (var text in layout.Texts)
        {
            DrawText(graphics, text, wrap: text.Box.Height > text.FontMm * 1.8 && !text.Monospace && !text.RightAligned);
        }

        if (layout.Barcode is { } barcode && layout.BarcodeBox is { } box)
        {
            DrawBarcode(graphics, barcode, box);
        }
    }

    private static void DrawText(Graphics graphics, LabelText text, bool wrap)
    {
        var box = new RectangleF(Units(text.Box.X), Units(text.Box.Y), Units(text.Box.Width), Units(text.Box.Height));
        var style = text.Bold ? FontStyle.Bold : FontStyle.Regular;
        var family = text.Monospace ? MonoFamily : SansFamily;
        using var format = new StringFormat(StringFormatFlags.NoClip)
        {
            Alignment = text.RightAligned ? StringAlignment.Far : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };

        // Several-line text (the product name on tall labels) wraps and is trimmed; every other text stays on one line and
        // shrinks until it fits, so a price is never cut.
        var size = (float)text.FontMm;
        if (wrap)
        {
            format.LineAlignment = StringAlignment.Near;
        }
        else
        {
            format.FormatFlags |= StringFormatFlags.NoWrap;
            var minimum = size * 0.45f;
            while (size > minimum)
            {
                using var probe = new Font(family, Units(size), style, GraphicsUnit.Display);
                if (graphics.MeasureString(text.Text, probe, int.MaxValue, format).Width <= box.Width)
                {
                    break;
                }

                size *= 0.92f;
            }
        }

        using var font = new Font(family, Units(size), style, GraphicsUnit.Display);
        graphics.DrawString(text.Text, font, Brushes.Black, box, format);
    }

    private static void DrawBarcode(Graphics graphics, BarcodeModules barcode, LabelBox box)
    {
        var dot = 100f / Math.Max(1f, graphics.DpiX);
        var module = Units(LabelLayout.ModuleWidthMm(barcode, box, graphics.DpiX));
        var width = module * barcode.Count;
        var left = Units(box.X) + ((Units(box.Width) - width) / 2f);
        left = (float)Math.Round(left / dot) * dot;
        var top = Units(box.Y);
        var height = Units(box.Height);

        var run = -1;
        for (var i = 0; i <= barcode.Count; i++)
        {
            var bar = i < barcode.Count && barcode.Bars[i];
            if (bar && run < 0)
            {
                run = i;
            }
            else if (!bar && run >= 0)
            {
                graphics.FillRectangle(Brushes.Black, left + (run * module), top, (i - run) * module, height);
                run = -1;
            }
        }
    }
}
