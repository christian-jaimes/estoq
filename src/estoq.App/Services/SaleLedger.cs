using System.Globalization;
using Estoq.Core.Sales;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>One line of a stored sale. Name, SKU and variant come from the article table when the sale is read; the sale itself stores the article, quantities, price and cost.</summary>
public sealed record LedgerLine(string ArticleId, string Name, string Sku, string Variant, int Quantity, int ReturnedQuantity, decimal UnitPrice, decimal UnitCost);

/// <summary>A stored sale with its lines and payments. Amounts are in the base currency except each payment's own amount.</summary>
public sealed record LedgerSale(
    string ReceiptNumber,
    DateTime SoldAt,
    Guid StaffId,
    SaleStatus Status,
    decimal DiscountPercent,
    decimal TaxPercent,
    TaxMode TaxMode,
    SaleTotals Totals,
    decimal Refunded,
    IReadOnlyList<LedgerLine> Lines,
    IReadOnlyList<SalePaymentRecord> Payments);

/// <summary>
/// The saved sales (<c>dummy_sales.csv</c>, <c>dummy_sale_lines.csv</c>, <c>dummy_sale_payments.csv</c>). The Sales page, the Returns search and the
/// till all read and write this one ledger, so a receipt is the same everywhere. The back end replaces it with the sales, sale_items and payments tables.
/// </summary>
public interface ISaleLedger
{
    IReadOnlyList<LedgerSale> All();

    /// <summary>The sale with this receipt number, written with or without leading zeros or a "S-" prefix; null when there is none.</summary>
    LedgerSale? Find(string receiptNumber);

    /// <summary>The next unused receipt number, six digits.</summary>
    string NextReceiptNumber();

    /// <summary>Adds the sale, or replaces the stored one with the same receipt number (a return changes quantities and the refund).</summary>
    void Save(LedgerSale sale);

    /// <summary>Receipt numbers are six digits; anything typed around them ("#", "S-", spaces) is ignored.</summary>
    static string Normalize(string receiptNumber)
    {
        var digits = new string(receiptNumber.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? receiptNumber.Trim() : digits.TrimStart('0').PadLeft(6, '0');
    }
}

public sealed class CsvSaleLedger : ISaleLedger
{
    public const string SalesFile = "dummy_sales.csv";
    public const string LinesFile = "dummy_sale_lines.csv";
    public const string PaymentsFile = "dummy_sale_payments.csv";

    private const string SalesHeader = "receipt_number,sold_at,staff_id,status,discount_percent,tax_percent,tax_mode,base_currency,subtotal_amount,discount_amount,tax_amount,total_amount,refunded_amount";
    private const string LinesHeader = "receipt_number,line_number,article_id,quantity,returned_quantity,unit_price,unit_cost";
    private const string PaymentsHeader = "receipt_number,payment_method,currency,amount,exchange_rate";

    private readonly string _baseCurrency;

    public CsvSaleLedger(IStoreSettingsTable store) => _baseCurrency = store.Value(StoreKeys.BaseCurrency, Currencies.Default);

    public IReadOnlyList<LedgerSale> All()
    {
        var articles = Articles();
        var lines = CsvFile.Read(LinesFile)
            .GroupBy(row => CsvFile.Get(row, "receipt_number"))
            .ToDictionary(group => group.Key, group => group.OrderBy(row => CsvFile.Integer(CsvFile.Get(row, "line_number"))).Select(row => ToLine(row, articles)).ToList());
        var payments = CsvFile.Read(PaymentsFile)
            .GroupBy(row => CsvFile.Get(row, "receipt_number"))
            .ToDictionary(group => group.Key, group => group.Select(ToPayment).ToList());

        var result = new List<LedgerSale>();
        foreach (var row in CsvFile.Read(SalesFile))
        {
            var receipt = CsvFile.Get(row, "receipt_number");
            if (receipt.Length == 0 || !CsvFile.TryParseStamp(CsvFile.Get(row, "sold_at"), out var at))
            {
                continue;
            }

            result.Add(new LedgerSale(
                receipt,
                at,
                Guid.TryParse(CsvFile.Get(row, "staff_id"), out var staff) ? staff : Guid.Empty,
                Enum.TryParse<SaleStatus>(CsvFile.Get(row, "status"), true, out var status) ? status : SaleStatus.Completed,
                CsvFile.Decimal(CsvFile.Get(row, "discount_percent")),
                CsvFile.Decimal(CsvFile.Get(row, "tax_percent")),
                Enum.TryParse<TaxMode>(CsvFile.Get(row, "tax_mode"), true, out var mode) ? mode : TaxMode.Included,
                new SaleTotals(
                    CsvFile.Decimal(CsvFile.Get(row, "subtotal_amount")),
                    CsvFile.Decimal(CsvFile.Get(row, "discount_amount")),
                    CsvFile.Decimal(CsvFile.Get(row, "tax_amount")),
                    CsvFile.Decimal(CsvFile.Get(row, "total_amount"))),
                CsvFile.Decimal(CsvFile.Get(row, "refunded_amount")),
                lines.GetValueOrDefault(receipt) ?? [],
                payments.GetValueOrDefault(receipt) ?? []));
        }

        return result;
    }

    public LedgerSale? Find(string receiptNumber)
    {
        var key = ISaleLedger.Normalize(receiptNumber);
        return All().FirstOrDefault(sale => ISaleLedger.Normalize(sale.ReceiptNumber) == key);
    }

    public string NextReceiptNumber()
    {
        var last = CsvFile.Read(SalesFile)
            .Select(row => int.TryParse(CsvFile.Get(row, "receipt_number"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return (last + 1).ToString("D6", CultureInfo.InvariantCulture);
    }

    public void Save(LedgerSale sale)
    {
        ArgumentNullException.ThrowIfNull(sale);
        var key = ISaleLedger.Normalize(sale.ReceiptNumber);
        bool Other(string receipt) => ISaleLedger.Normalize(receipt) != key;

        var sales = CsvFile.Read(SalesFile).Where(row => Other(CsvFile.Get(row, "receipt_number"))).Select(Rebuild(
            "receipt_number", "sold_at", "staff_id", "status", "discount_percent", "tax_percent", "tax_mode", "base_currency",
            "subtotal_amount", "discount_amount", "tax_amount", "total_amount", "refunded_amount")).ToList();
        var lines = CsvFile.Read(LinesFile).Where(row => Other(CsvFile.Get(row, "receipt_number"))).Select(Rebuild(
            "receipt_number", "line_number", "article_id", "quantity", "returned_quantity", "unit_price", "unit_cost")).ToList();
        var payments = CsvFile.Read(PaymentsFile).Where(row => Other(CsvFile.Get(row, "receipt_number"))).Select(Rebuild(
            "receipt_number", "payment_method", "currency", "amount", "exchange_rate")).ToList();

        var receipt = sale.ReceiptNumber;
        sales.Add(CsvFile.Line(
            receipt,
            CsvFile.Stamp(sale.SoldAt),
            sale.StaffId == Guid.Empty ? string.Empty : sale.StaffId.ToString("D", CultureInfo.InvariantCulture),
            sale.Status.ToString(),
            CsvFile.Number(sale.DiscountPercent),
            CsvFile.Number(sale.TaxPercent),
            sale.TaxMode.ToString(),
            _baseCurrency,
            CsvFile.Number(sale.Totals.Subtotal),
            CsvFile.Number(sale.Totals.Discount),
            CsvFile.Number(sale.Totals.Tax),
            CsvFile.Number(sale.Totals.Total),
            CsvFile.Number(sale.Refunded)));
        lines.AddRange(sale.Lines.Select((line, index) => CsvFile.Line(
            receipt,
            (index + 1).ToString(CultureInfo.InvariantCulture),
            line.ArticleId,
            line.Quantity.ToString(CultureInfo.InvariantCulture),
            line.ReturnedQuantity.ToString(CultureInfo.InvariantCulture),
            CsvFile.Number(line.UnitPrice),
            CsvFile.Number(line.UnitCost))));
        payments.AddRange(sale.Payments.Select(payment => CsvFile.Line(
            receipt, payment.Method.ToString(), payment.Currency, CsvFile.Number(payment.Amount), CsvFile.Number(payment.Rate))));

        CsvFile.Write(SalesFile, SalesHeader, sales.OrderBy(Receipt, StringComparer.Ordinal));
        CsvFile.Write(LinesFile, LinesHeader, lines.OrderBy(Receipt, StringComparer.Ordinal));
        CsvFile.Write(PaymentsFile, PaymentsHeader, payments.OrderBy(Receipt, StringComparer.Ordinal));
    }

    private static string Receipt(string line) => line[..line.IndexOf(',', StringComparison.Ordinal)];

    private static Func<Dictionary<string, string>, string> Rebuild(params string[] columns) =>
        row => CsvFile.Line([.. columns.Select(column => CsvFile.Get(row, column))]);

    private static Dictionary<string, Dictionary<string, string>> Articles() => CsvFile.Read(StockMovementLog.ArticleFile)
        .Where(row => CsvFile.Get(row, "article_id").Length > 0)
        .GroupBy(row => CsvFile.Get(row, "article_id"), StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

    private static LedgerLine ToLine(Dictionary<string, string> row, Dictionary<string, Dictionary<string, string>> articles)
    {
        var id = CsvFile.Get(row, "article_id");
        articles.TryGetValue(id, out var article);
        var variant = article is null
            ? string.Empty
            : string.Join(" / ", new[] { CsvFile.Get(article, "color"), CsvFile.Get(article, "size") }.Where(part => part.Length > 0));
        return new LedgerLine(
            id,
            article is null ? id : CsvFile.Get(article, "article_name"),
            article is null ? id : CsvFile.Get(article, "sku"),
            variant,
            CsvFile.Integer(CsvFile.Get(row, "quantity")),
            CsvFile.Integer(CsvFile.Get(row, "returned_quantity")),
            CsvFile.Decimal(CsvFile.Get(row, "unit_price")),
            CsvFile.Decimal(CsvFile.Get(row, "unit_cost")));
    }

    private static SalePaymentRecord ToPayment(Dictionary<string, string> row) => new(
        Enum.TryParse<PaymentMethod>(CsvFile.Get(row, "payment_method"), true, out var method) ? method : PaymentMethod.Other,
        CsvFile.Get(row, "currency"),
        CsvFile.Decimal(CsvFile.Get(row, "amount")),
        CsvFile.Decimal(CsvFile.Get(row, "exchange_rate")) is var rate and > 0m ? rate : 1m);
}
