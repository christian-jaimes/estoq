using System.Globalization;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Estoq.Core.Sales;
using Estoq.Core.Setup;
using PaymentMethod = Estoq.Core.Sales.PaymentMethod;

namespace Estoq.App.Services;

/// <summary>One line of a stored sale. Name, SKU and variant come from the article table when the sale is read; the sale itself stores the article, quantities, price and cost.</summary>
public sealed record LedgerLine(string ArticleId, string Name, string Sku, string Variant, int Quantity, int ReturnedQuantity, decimal UnitPrice, decimal UnitCost);

/// <summary>A stored sale with its lines and payments. Amounts are in the base currency except each payment's own amount.</summary>
public sealed record LedgerSale(
    string ReceiptNumber,
    DateTime SoldAt,
    int StaffId,
    SaleStatus Status,
    decimal DiscountPercent,
    decimal TaxPercent,
    TaxMode TaxMode,
    SaleTotals Totals,
    decimal Refunded,
    IReadOnlyList<LedgerLine> Lines,
    IReadOnlyList<SalePaymentRecord> Payments);

/// <summary>
/// The saved sales. The Sales page, the Returns search and the
/// till all read and write this one ledger, so a receipt is the same everywhere. The back end replaces it with the sales, sale_items and payments tables.
/// </summary>
public interface ISaleLedger
{
    /// <summary>The newest sales that are not voided and whose receipt number contains these digits, at most <paramref name="max"/>.</summary>
    IReadOnlyList<LedgerSale> SearchByNumber(string digits, int max);

    /// <summary>The sale with this receipt number, however it is typed (000004, 4, S-000004).</summary>
    LedgerSale? Find(string receiptNumber);

    /// <summary>Digits only, six wide: "S-4" and "000004" are the same receipt.</summary>
    static string Normalize(string receiptNumber)
    {
        var digits = new string(receiptNumber.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? receiptNumber.Trim() : digits.TrimStart('0').PadLeft(6, '0');
    }
}

/// <summary>Reads sales, their lines and payments from the database. Writing happens in the till and returns services, one transaction each.</summary>
public sealed class DbSaleLedger(IAppDatabase database) : ISaleLedger
{
    public IReadOnlyList<LedgerSale> SearchByNumber(string digits, int max)
    {
        using var context = database.Open();
        var sales = context.Sales.AsNoTracking()
            .Where(s => s.Status != "Voided" && EF.Functions.Like(s.ReceiptNumber, "%" + digits + "%"))
            .OrderByDescending(s => s.SoldAt).ThenByDescending(s => s.SaleId)
            .Take(max)
            .Include(s => s.Items).Include(s => s.Payments)
            .ToList();
        return Map(context, sales);
    }

    public LedgerSale? Find(string receiptNumber)
    {
        var key = ISaleLedger.Normalize(receiptNumber);
        using var context = database.Open();
        var sale = context.Sales.AsNoTracking().Include(s => s.Items).Include(s => s.Payments).FirstOrDefault(s => s.ReceiptNumber == key);
        return sale is null ? null : Map(context, [sale])[0];
    }

    internal static List<LedgerSale> Map(EstoqDbContext context, List<Sale> sales)
    {
        var ids = sales.SelectMany(s => s.Items).Select(i => i.VariantId).Distinct().ToList();
        var variants = CatalogQueries.Variants(context).Where(row => ids.Contains(row.Variant.VariantId)).ToDictionary(row => row.Id);
        var currencies = context.Currencies.AsNoTracking().ToDictionary(c => c.CurrencyId, c => c.CurrencyCode);
        var methods = context.PaymentMethods.AsNoTracking().ToDictionary(m => m.PaymentMethodId, m => m.MethodCode);

        return [.. sales.Select(sale => new LedgerSale(
            sale.ReceiptNumber,
            AppDatabase.Local(sale.SoldAt),
            sale.UserId,
            Enum.TryParse<SaleStatus>(sale.Status, true, out var status) ? status : SaleStatus.Completed,
            Scaled.ToDecimal(sale.DiscountPercent),
            Scaled.ToDecimal(sale.TaxPercent),
            Enum.TryParse<TaxMode>(sale.TaxMode, true, out var mode) ? mode : TaxMode.Included,
            new SaleTotals(Scaled.ToDecimal(sale.SubtotalAmount), Scaled.ToDecimal(sale.DiscountAmount), Scaled.ToDecimal(sale.TaxAmount), Scaled.ToDecimal(sale.TotalAmount)),
            Scaled.ToDecimal(sale.RefundedAmount),
            [.. sale.Items.OrderBy(i => i.LineNumber).Select(item =>
            {
                variants.TryGetValue(item.VariantId, out var row);
                return new LedgerLine(
                    CatalogQueries.Text(item.VariantId),
                    row?.Product.ProductName ?? CatalogQueries.Text(item.VariantId),
                    row?.Variant.Sku ?? CatalogQueries.Text(item.VariantId),
                    row?.VariantText ?? string.Empty,
                    item.Quantity,
                    item.ReturnedQuantity,
                    Scaled.ToDecimal(item.UnitPrice),
                    Scaled.ToDecimal(item.UnitCost));
            })],
            [.. sale.Payments.OrderBy(p => p.PaymentId).Select(payment => new SalePaymentRecord(
                Enum.TryParse<PaymentMethod>(methods.GetValueOrDefault(payment.PaymentMethodId), true, out var method) ? method : PaymentMethod.Other,
                currencies.GetValueOrDefault(payment.CurrencyId, string.Empty),
                Scaled.ToDecimal(payment.Amount),
                payment.ExchangeRate > 0 ? Scaled.ToDecimal(payment.ExchangeRate) : 1m))]))];
    }
}
