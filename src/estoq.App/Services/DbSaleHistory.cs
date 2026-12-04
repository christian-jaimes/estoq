using Estoq.Core.Returns;
using Estoq.Core.Sales;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>
/// The sales the return flow can find, read from the database. A voided sale is not listed (nothing to return). Returns are written by
/// the returns service in one transaction that also counts the returned units, so a second return cannot exceed the sale.
/// </summary>
public sealed class DbSaleHistory : ISaleHistory
{
    private readonly ISaleLedger _ledger;

    public DbSaleHistory(ISaleLedger ledger) => _ledger = ledger;

    public SettledSale? Find(string receiptNumber) =>
        _ledger.Find(receiptNumber) is { Status: not SaleStatus.Voided } sale ? ToSettled(sale) : null;

    public IReadOnlyList<SettledSale> Search(string text, int max)
    {
        var digits = new string((text ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 0)
        {
            return [];
        }

        return _ledger.All()
            .Where(sale => sale.Status != SaleStatus.Voided && sale.ReceiptNumber.Contains(digits, StringComparison.Ordinal))
            .OrderByDescending(sale => sale.SoldAt)
            .Take(max)
            .Select(ToSettled)
            .ToList();
    }

    private static SettledSale ToSettled(LedgerSale sale) => new(
        ISaleLedger.Normalize(sale.ReceiptNumber),
        sale.SoldAt,
        [.. sale.Lines.Select(line => new SoldLine(
            line.ArticleId,
            line.Name,
            line.Sku,
            line.Variant.Length > 0 ? line.Variant.Replace(" / ", " · ", StringComparison.Ordinal) : line.Sku,
            line.UnitPrice,
            line.Quantity,
            line.ReturnedQuantity))],
        sale.Totals.Subtotal,
        sale.Totals.Total,
        sale.Refunded);
}
