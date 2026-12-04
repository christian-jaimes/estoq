using System.Globalization;
using System.Text;
using Estoq.Core.Roles;
using Estoq.UseCases.Auditing;
using Estoq.UseCases.Security;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Estoq.App.Services;

public interface IReportExportService
{
    /// <summary>Asks where to save and writes <paramref name="csv"/> there (UTF-8 with a byte-order mark, so spreadsheets read accents). Null when cancelled.</summary>
    Task<string?> SaveCsvAsync(string suggestedName, string csv);
}

public sealed class ReportExportService(ActionGuard guard, IActorProvider actors, IAuditWriter audit) : IReportExportService
{
    public async Task<string?> SaveCsvAsync(string suggestedName, string csv)
    {
        // Only managers and owners export, checked here as well as on the button; every export is audited.
        guard.Require(actors.Current, Permission.ExportCsv);
        var window = App.Current.MainWindow;
        if (window is null)
        {
            return null;
        }

        var picker = new FileSavePicker { SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add("CSV", [".csv"]);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        var file = await picker.PickSaveFileAsync();
        if (file is null)
        {
            return null;
        }

        await FileIO.WriteBytesAsync(file, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv)]);
        audit.Write([new AuditEvent(AuditEvents.DataExported, "dashboard_report", file.Name, "rows", null,
            Math.Max(0, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1).ToString(CultureInfo.InvariantCulture),
            actors.Current.UserId, null, DateTime.UtcNow)]);
        return file.Path;
    }
}
