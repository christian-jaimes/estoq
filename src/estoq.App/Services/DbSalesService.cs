using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Core.Sales;

namespace Estoq.App.Services;

/// <summary>
/// The saved sales the Sales page lists, read from the sale ledger (<c>dummy_sales.csv</c>, <c>dummy_sale_lines.csv</c>, <c>dummy_sale_payments.csv</c>).
/// The till adds to the same ledger and Returns updates it, so the page always shows what really happened. Staff names come from the staff table.
/// </summary>
public sealed class DbSalesService : ISalesService
{
    private readonly ISaleLedger _ledger;
    private readonly IStaffRepository _staff;
    private readonly ISettingsService _settings;
    private readonly IActorProvider _actors;

    public DbSalesService(ISaleLedger ledger, IStaffRepository staff, ISettingsService settings, IActorProvider actors)
    {
        _ledger = ledger;
        _staff = staff;
        _settings = settings;
        _actors = actors;
    }

    public string BaseCurrency => _settings.GetStore().BaseCurrency;

    /// <summary>The sales the signed-in person may read: the whole shop for managers and owners, only their own for cashiers, who never get cost prices.</summary>
    public IReadOnlyList<SaleRecord> GetSales()
    {
        var actor = _actors.Current;
        var scope = ActionGuard.ReadScope(actor, Permission.ViewSalesHistory);
        var showCosts = ActionGuard.CanSeeCosts(actor);
        return [.. _ledger.All()
            .Where(sale => scope == Access.Yes || (scope == Access.Own && sale.StaffId == actor.UserId))
            .Select(sale => new SaleRecord(
                "S-" + sale.ReceiptNumber,
                sale.SoldAt,
                _staff.NameOf(sale.StaffId),
                sale.Status,
                [.. sale.Lines.Select(line => new SaleLineRecord(line.Name, line.Sku, line.Variant, line.Quantity, line.UnitPrice, showCosts ? line.UnitCost : 0m))],
                sale.DiscountPercent,
                sale.TaxPercent,
                sale.Totals,
                sale.Payments))];
    }

    public IReadOnlyList<string> GetStaffNames() => GetSales()
        .Select(sale => sale.Staff)
        .Where(name => name.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public void RecordExport(int rowCount)
    {
        // The export itself is guarded and audited where the file is written (CsvExportService).
    }
}
