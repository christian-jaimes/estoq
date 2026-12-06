using Estoq.Core.Feedback;
using Estoq.Core.Labels;

namespace Estoq.App.Services;

/// <summary>
/// Prints labels and tells the person what happened (a toast, also kept in the notification log). Add product uses it for
/// the automatic printing after a save and for Print labels; Inventory uses it for the detail panel.
/// </summary>
public interface ILabelService
{
    /// <summary>True when labels print by themselves after products are added: switched on and a label printer chosen.</summary>
    bool AutoPrintEnabled { get; }

    /// <summary>The sticker job for a variant under the store's label options (which lines show, which barcode), in the store language.</summary>
    LabelJob Job(LabelSource source, int copies);

    /// <summary>Prints the jobs behind the busy pill and shows the result. False when nothing was printed.</summary>
    Task<bool> PrintAsync(IReadOnlyList<LabelJob> jobs);
}

public sealed class LabelService : ILabelService
{
    private readonly ILabelPrinter _printer;
    private readonly ILocalizer _localizer;

    public LabelService(ILabelPrinter printer, ILocalizer localizer)
    {
        _printer = printer;
        _localizer = localizer;
    }

    public bool AutoPrintEnabled => _printer.Settings.ShouldAutoPrint;

    public LabelJob Job(LabelSource source, int copies)
    {
        ArgumentNullException.ThrowIfNull(source);
        var captions = new LabelCaptions(_localizer["Labels_Size"], _localizer["Labels_Colour"], _localizer["Labels_Sku"], _localizer["Labels_Price"]);
        return new LabelJob(source.ToData(_printer.Settings, captions), LabelCopies.ForUnits(copies));
    }

    public async Task<bool> PrintAsync(IReadOnlyList<LabelJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var count = jobs.Sum(job => Math.Clamp(job.Copies, 0, LabelCopies.Max));
        if (count == 0)
        {
            UserFeedback.Error("Labels_NothingToPrint");
            return false;
        }

        var result = await UserFeedback.RunAsync("Busy_PrintingLabels", () => _printer.PrintAsync(jobs));
        switch (result)
        {
            case LabelPrintResult.Printed:
                UserFeedback.Show(
                    ToastKind.Success,
                    count == 1 ? _localizer["Labels_PrintedOne"] : _localizer.Format("Labels_Printed", count.ToString("N0", _localizer.Culture)));
                return true;
            case LabelPrintResult.NoPrinter:
                UserFeedback.Error("Labels_NoPrinter");
                return false;
            default:
                UserFeedback.Error("Labels_Failed");
                return false;
        }
    }
}
