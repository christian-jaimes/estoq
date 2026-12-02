using System.Globalization;
using Estoq.Core.Returns;

namespace Estoq.App.Services;

/// <summary>
/// Saves returns on the dummy data files. Returned units are appended to <c>dummy_stock_movements.csv</c> as "return" rows and exchange items as "sale" rows
/// (stock on hand is still the sum of an article's movements), the sale in the ledger gets its returned units and refund, and the return itself is
/// logged in <c>dummy_returns.csv</c> with its number.
/// </summary>
public sealed class CsvReturnsService : IReturnsService
{
    private const string ReturnsFile = "dummy_returns.csv";
    private const string ReturnsHeader = "return_number,receipt_number,staff_id,return_type,reason,note,refund_amount,created_at";

    private readonly ISaleHistory _history;
    private readonly INotificationService _notifications;
    private readonly ISessionService _session;
    private readonly IStoreSettingsTable _store;

    public CsvReturnsService(ISaleHistory history, INotificationService notifications, ISessionService session, IStoreSettingsTable store)
    {
        _history = history;
        _notifications = notifications;
        _session = session;
        _store = store;
    }

    /// <summary>The store's return window in days (Settings); null when it is not set, meaning no limit.</summary>
    public int? ReturnWindowDays => CsvFile.Integer(_store.Value(StoreKeys.ReturnWindowDays)) is > 0 and var days ? days : null;

    public SettledSale? FindSale(string receiptNumber) => _history.Find(receiptNumber);

    public IReadOnlyList<SettledSale> SearchSales(string text, int max) => _history.Search(text, max);

    public ReturnReceipt Save(ReturnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var staffId = _session.CurrentUser?.StaffId ?? Guid.Empty;
        var number = ReturnRules.FormatReturnNumber(LastReturnNumber() + 1);
        var movementIds = WriteMovements(request, staffId, _store.DefaultLocation());
        WriteReturn(number, request, staffId);

        if (request.SaleNumber is { } saleNumber)
        {
            _history.ApplyReturn(saleNumber, request.Returned, request.RefundBase);
            _history.AddItems(saleNumber, request.NewItems);
        }
        else
        {
            // A return without a receipt is allowed at the current price and flagged for the owner.
            _notifications.Add(new AppNotification(
                $"return-{number}",
                NotificationKind.ReturnWithoutReceipt,
                [number],
                [number],
                DateTimeOffset.Now,
                false));
        }

        return new ReturnReceipt(number, movementIds.Count > 0 ? movementIds[0] : string.Empty);
    }

    private static int LastReturnNumber() => CsvFile.Read(ReturnsFile)
        .Select(row => CsvFile.Get(row, "return_number"))
        .Where(id => id.StartsWith("R-", StringComparison.OrdinalIgnoreCase))
        .Select(id => int.TryParse(id.AsSpan(2), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0)
        .DefaultIfEmpty(0).Max();

    private static void WriteReturn(string number, ReturnRequest request, Guid staffId)
    {
        if (!CsvFile.Exists(ReturnsFile))
        {
            CsvFile.Write(ReturnsFile, ReturnsHeader, []);
        }

        var reason = request.Reason is { } chosen ? Describe(chosen, string.Empty) : string.Empty;
        CsvFile.Append(ReturnsFile,
        [
            CsvFile.Line(
                number,
                request.SaleNumber ?? string.Empty,
                StockMovementLog.StaffText(staffId),
                request.Type.ToString().ToLowerInvariant(),
                reason,
                request.Note,
                CsvFile.Number(request.RefundBase),
                CsvFile.Stamp(DateTime.Now)),
        ]);
    }

    /// <summary>The return's reason and note as "&lt;reason&gt; - &lt;note&gt;"; just one of them when the other is empty. The reason is stored in English.</summary>
    internal static string Describe(ReturnReason? reason, string note)
    {
        var text = reason switch
        {
            ReturnReason.ChangeOfMind => "Change of mind",
            ReturnReason.WrongSize => "Wrong size",
            ReturnReason.Defective => "Defective or damaged",
            ReturnReason.WrongItem => "Wrong item",
            ReturnReason.Other => "Other",
            _ => string.Empty,
        };
        return StockMovementLog.Describe(text, note);
    }

    /// <summary>Logs the returned units as "return" rows carrying the original receipt number, and exchange items as "sale" rows with the same receipt number.</summary>
    private static IReadOnlyList<string> WriteMovements(ReturnRequest request, Guid staffId, string location)
    {
        var receipt = request.SaleNumber ?? string.Empty;
        var description = Describe(request.Reason, request.Note);
        var entries = request.Returned.Select(line => new MovementEntry(line.VariantId, "return", line.UnitPrice, line.Quantity, receipt, description)).ToList();
        // Exchange items inherit the receipt number, so they can be returned or exchanged later like any item of that sale.
        entries.AddRange(request.NewItems.Select(line => new MovementEntry(line.VariantId, "sale", line.UnitPrice, -line.Quantity, receipt)));
        return StockMovementLog.Append(entries, staffId, location);
    }
}
