using Estoq.Core.Sales;

namespace Estoq.App.Services;

/// <summary>
/// The saved sales the Sales page lists, read from the sale ledger (<c>dummy_sales.csv</c>, <c>dummy_sale_lines.csv</c>, <c>dummy_sale_payments.csv</c>).
/// The till adds to the same ledger and Returns updates it, so the page always shows what really happened. Staff names come from the staff table.
/// </summary>
public sealed class CsvSalesService : ISalesService
{
    private readonly ISaleLedger _ledger;
    private readonly IStaffRepository _staff;
    private readonly ISettingsService _settings;

    public CsvSalesService(ISaleLedger ledger, IStaffRepository staff, ISettingsService settings)
    {
        _ledger = ledger;
        _staff = staff;
        _settings = settings;
    }

    public string BaseCurrency => _settings.GetStore().BaseCurrency;

    public IReadOnlyList<SaleRecord> GetSales() => _ledger.All()
        .Select(sale => new SaleRecord(
            "S-" + sale.ReceiptNumber,
            sale.SoldAt,
            _staff.NameOf(sale.StaffId),
            sale.Status,
            [.. sale.Lines.Select(line => new SaleLineRecord(line.Name, line.Sku, line.Variant, line.Quantity, line.UnitPrice, line.UnitCost))],
            sale.DiscountPercent,
            sale.TaxPercent,
            sale.Totals,
            sale.Payments))
        .ToList();

    public IReadOnlyList<string> GetStaffNames() => GetSales()
        .Select(sale => sale.Staff)
        .Where(name => name.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public void RecordExport(int rowCount)
    {
        // The audit log arrives with the back end (docs/technical/data-model.md); nothing to write yet.
    }
}
