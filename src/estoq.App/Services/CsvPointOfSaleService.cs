using System.Globalization;
using Estoq.Core.Roles;
using Estoq.Core.Sales;

namespace Estoq.App.Services;

/// <summary>
/// The till on the dummy data files. The catalog is the article table (<c>dummy_article.csv</c>) with stock on hand summed from the movements
/// (<c>dummy_stock_movements.csv</c>), read fresh each time so stock changed elsewhere shows up. Currencies, rates, tax and discounts come from the
/// store settings; a completed sale is written to the sale ledger and its stock movements are logged with the receipt number and the signed-in person.
/// </summary>
public sealed class CsvPointOfSaleService : IPointOfSaleService
{
    private readonly ISettingsService _settings;
    private readonly INotificationService _notifications;
    private readonly ISaleLedger _ledger;
    private readonly ISessionService _session;
    private readonly IStoreSettingsTable _store;

    public CsvPointOfSaleService(INotificationService notifications, ISaleLedger ledger, ISettingsService settings, ISessionService session, IStoreSettingsTable store)
    {
        _settings = settings;
        _notifications = notifications;
        _ledger = ledger;
        _session = session;
        _store = store;
    }

    public UserRole CurrentRole => _session.Role;

    public SaleSettings GetSettings()
    {
        var store = _settings.GetStore();
        var current = _settings.CurrentRates();
        var rates = new ExchangeRates(
            store.BaseCurrency,
            current.Where(rate => !rate.IsBase && rate.Entry is not null).ToDictionary(rate => rate.Currency, rate => rate.Entry!.Rate, StringComparer.OrdinalIgnoreCase));
        return new SaleSettings(rates, [store.BaseCurrency, .. store.AcceptedCurrencies], store.TaxRate, store.TaxMode, _settings.GetDiscounts());
    }

    /// <summary>How often each payment method was used in the stored sales, so the till shows the store's usual methods first.</summary>
    public IReadOnlyDictionary<PaymentMethod, int> GetPaymentMethodUsage()
    {
        var counts = _ledger.All()
            .SelectMany(sale => sale.Payments)
            .GroupBy(payment => payment.Method)
            .ToDictionary(group => group.Key, group => group.Count());
        return PaymentMethods.All.ToDictionary(method => method, method => counts.GetValueOrDefault(method));
    }

    public SaleVariant? FindByCode(string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        return LoadCatalog().FirstOrDefault(v =>
            string.Equals(v.Barcode, trimmed, StringComparison.Ordinal)
            || string.Equals(v.Sku, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<SaleVariant> Search(string text, int maxResults)
    {
        var query = text.Trim();
        if (query.Length == 0)
        {
            return [];
        }

        return LoadCatalog()
            .Where(v => v.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || v.Barcode.Contains(query, StringComparison.OrdinalIgnoreCase)
                || v.Sku.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(v => v.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)
                || v.Barcode.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                || v.Sku.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Take(maxResults)
            .ToList();
    }

    public SaleReceipt Complete(SaleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settlement = PaymentSettlement.Calculate(request.Totals.Total, request.Payments, request.Rates);
        var number = _ledger.NextReceiptNumber();
        var staffId = _session.CurrentUser?.StaffId ?? Guid.Empty;
        var catalog = LoadCatalog();

        foreach (var line in request.Lines)
        {
            var variant = catalog.FirstOrDefault(v => v.VariantId == line.VariantId);
            if (variant is not null && StockCheck.UnitsWithoutStock(variant.OnHand, line.Quantity) > 0)
            {
                _notifications.Add(new AppNotification(
                    $"sale-{number}-{variant.VariantId}",
                    NotificationKind.SoldWithoutStock,
                    [variant.Name],
                    [number],
                    DateTimeOffset.Now,
                    false));
            }
        }

        // The sale goes to the ledger first, then its stock movements are logged with the receipt number (stock on hand is the sum of the movements).
        var store = _settings.GetStore();
        var costs = CsvFile.Read(StockMovementLog.ArticleFile)
            .GroupBy(row => CsvFile.Get(row, "article_id"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => CsvFile.Decimal(CsvFile.Get(group.First(), "standard_cost_price")), StringComparer.OrdinalIgnoreCase);
        _ledger.Save(new LedgerSale(
            number,
            DateTime.Now,
            staffId,
            SaleStatus.Completed,
            request.DiscountPercent,
            store.TaxRate.Percent,
            store.TaxMode,
            request.Totals,
            0m,
            [.. request.Lines.Select(line => new LedgerLine(
                line.VariantId, line.Name, line.Sku, string.Empty, line.Quantity, 0, line.UnitPrice, costs.GetValueOrDefault(line.VariantId)))],
            SavedPayments(request, settlement)));
        StockMovementLog.Append(
            [.. request.Lines.Select(line => new MovementEntry(line.VariantId, "sale", line.UnitPrice, -line.Quantity, number))],
            staffId,
            _store.DefaultLocation());

        return new SaleReceipt(number, request.Totals, settlement.Change);
    }

    /// <summary>The payments as saved: what each cost in its own currency at the sale's rate, less the change handed back out of the cash.</summary>
    private static List<SalePaymentRecord> SavedPayments(SaleRequest request, PaymentSettlement settlement)
    {
        var payments = request.Payments
            .Where(payment => payment.Amount > 0m)
            .Select(payment => new SalePaymentRecord(payment.Method, payment.Currency, payment.Amount, request.Rates.RateOf(payment.Currency)))
            .ToList();
        var cash = payments.FindLastIndex(payment => PaymentMethods.CanGiveChange(payment.Method));
        if (settlement.Change > 0m && cash >= 0)
        {
            var handedBack = Money.Round(settlement.Change * payments[cash].Rate);
            payments[cash] = payments[cash] with { Amount = Math.Max(0m, payments[cash].Amount - handedBack) };
        }

        return [.. payments.Where(payment => payment.Amount > 0m)];
    }

    /// <summary>
    /// Builds the till catalog from the article table (<c>dummy_article.csv</c>) and the stock movements fact table
    /// (<c>dummy_stock_movements.csv</c>): stock on hand is the sum of an article's movements across locations.
    /// </summary>
    private static List<SaleVariant> LoadCatalog()
    {
        var onHand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var movement in CsvFile.Read(StockMovementLog.MovementFile))
        {
            var article = CsvFile.Get(movement, "article_id");
            onHand[article] = onHand.GetValueOrDefault(article) + CsvFile.Integer(CsvFile.Get(movement, "stock_quantity"));
        }

        var catalog = new List<SaleVariant>();
        foreach (var article in CsvFile.Read(StockMovementLog.ArticleFile))
        {
            if (!CsvFile.Flag(CsvFile.Get(article, "is_active"), true))
            {
                continue;
            }

            var id = CsvFile.Get(article, "article_id");
            var name = CsvFile.Get(article, "article_name");
            var sku = CsvFile.Get(article, "sku");
            if (id.Length == 0 || name.Length == 0 || sku.Length == 0)
            {
                continue;
            }

            catalog.Add(new SaleVariant(id, name, sku, CsvFile.Get(article, "supplier_barcode"), CsvFile.Decimal(CsvFile.Get(article, "retail_selling_price")), Math.Max(0, onHand.GetValueOrDefault(id))));
        }

        return catalog;
    }
}
