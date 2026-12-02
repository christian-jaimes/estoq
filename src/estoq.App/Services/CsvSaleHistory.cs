using Estoq.Core.Returns;
using Estoq.Core.Sales;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>
/// The sales the return flow can find, read from the sale ledger (<c>dummy_sales.csv</c> and its line and payment tables). A voided sale is not
/// listed (nothing to return). Returned units and refunds are written back to the ledger, so a second return cannot exceed the sale, also after a restart.
/// </summary>
public sealed class CsvSaleHistory : ISaleHistory
{
    private readonly ISaleLedger _ledger;
    private readonly ISettingsService _settings;

    public CsvSaleHistory(ISaleLedger ledger, ISettingsService settings)
    {
        _ledger = ledger;
        _settings = settings;
    }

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

    public void AddItems(string receiptNumber, IReadOnlyList<CartLine> items)
    {
        if (items.Count == 0 || _ledger.Find(receiptNumber) is not { } sale)
        {
            return;
        }

        var lines = sale.Lines.ToList();
        foreach (var item in items)
        {
            var index = lines.FindIndex(line => line.ArticleId == item.VariantId);
            if (index >= 0)
            {
                lines[index] = lines[index] with { Quantity = lines[index].Quantity + item.Quantity };
            }
            else
            {
                lines.Add(new LedgerLine(item.VariantId, item.Name, item.Sku, string.Empty, item.Quantity, 0, item.UnitPrice, 0m));
            }
        }

        var store = _settings.GetStore();
        var added = SaleTotals.Calculate(items.Sum(item => item.LineTotal), 0m, store.TaxRate, store.TaxMode);
        var totals = sale.Totals with
        {
            Subtotal = sale.Totals.Subtotal + added.Subtotal,
            Tax = sale.Totals.Tax + added.Tax,
            Total = sale.Totals.Total + added.Total,
        };
        _ledger.Save(sale with { Lines = lines, Totals = totals, Status = Status(lines, sale.Status) });
    }

    public void ApplyReturn(string receiptNumber, IReadOnlyList<ReturnedLine> returned, decimal refund)
    {
        if (_ledger.Find(receiptNumber) is not { } sale)
        {
            return;
        }

        var lines = sale.Lines
            .Select(line => returned.Where(item => item.VariantId == line.ArticleId).Sum(item => item.Quantity) is > 0 and var units
                ? line with { ReturnedQuantity = line.ReturnedQuantity + units }
                : line)
            .ToList();
        _ledger.Save(sale with { Lines = lines, Refunded = sale.Refunded + refund, Status = Status(lines, sale.Status) });
    }

    /// <summary>Completed until every unit sold has come back; then Returned.</summary>
    private static SaleStatus Status(List<LedgerLine> lines, SaleStatus current) =>
        current == SaleStatus.Voided ? current
        : lines.Count > 0 && lines.All(line => line.ReturnedQuantity >= line.Quantity) ? SaleStatus.Returned
        : SaleStatus.Completed;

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
