using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Sales;
using Microsoft.EntityFrameworkCore;
using PaymentMethod = Estoq.Core.Sales.PaymentMethod;

namespace Estoq.App.Services;

/// <summary>The till on the database: lookups, then one transaction per sale (receipt number, lines, payments, stock).</summary>
public sealed class DbPointOfSaleService(
    INotificationService notifications,
    ISettingsService settings,
    ISessionService session,
    IStoreSettingsTable store,
    IAppDatabase database,
    ActionGuard guard,
    IActorProvider actors) : IPointOfSaleService
{
    public UserRole CurrentRole => session.Role;

    public SaleSettings GetSettings()
    {
        var profile = settings.GetStore();
        var current = settings.CurrentRates();
        var rates = new ExchangeRates(
            profile.BaseCurrency,
            current.Where(rate => !rate.IsBase && rate.Entry is not null).ToDictionary(rate => rate.Currency, rate => rate.Entry!.Rate, StringComparer.OrdinalIgnoreCase));
        return new SaleSettings(rates, [profile.BaseCurrency, .. profile.AcceptedCurrencies], profile.TaxRate, profile.TaxMode, settings.GetDiscounts());
    }

    private (DateTime At, IReadOnlyDictionary<PaymentMethod, int> Usage)? _usage;

    public IReadOnlyDictionary<PaymentMethod, int> GetPaymentMethodUsage()
    {
        // Only the order of the payment buttons depends on it, so a count a few minutes old is as good as a fresh one (counting every payment took seconds).
        if (_usage is { } hit && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10))
        {
            return hit.Usage;
        }

        using var context = database.Open();
        var counts = context.Payments.AsNoTracking()
            .Where(payment => payment.SaleId != null)
            .GroupBy(payment => payment.PaymentMethodId)
            .Select(g => new { MethodId = g.Key, Count = g.Count() })
            .ToList();
        var codes = context.PaymentMethods.AsNoTracking().ToDictionary(method => method.PaymentMethodId, method => method.MethodCode);
        var byCode = counts.Where(item => codes.ContainsKey(item.MethodId))
            .ToDictionary(item => codes[item.MethodId], item => item.Count, StringComparer.OrdinalIgnoreCase);
        var usage = PaymentMethods.All.ToDictionary(method => method, method => byCode.GetValueOrDefault(method.ToString()));
        _usage = (DateTime.UtcNow, usage);
        return usage;
    }

    public SaleVariant? FindByCode(string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        using var context = database.Open();
        var row = CatalogQueries.Variants(context).FirstOrDefault(r => r.Variant.IsActive
            && (r.Variant.SupplierBarcode == trimmed || r.Variant.InternalBarcode == trimmed || r.Variant.Sku == trimmed));
        return row is null ? null : ToSaleVariant(row);
    }

    public IReadOnlyList<SaleVariant> Search(string text, int maxResults)
    {
        var query = text.Trim();
        if (query.Length == 0)
        {
            return [];
        }

        using var context = database.Open();
        var rows = CatalogQueries.Variants(context)
            .Where(r => r.Variant.IsActive
                && (EF.Functions.Like(r.Product.ProductName, "%" + query + "%")
                    || EF.Functions.Like(r.Variant.Sku, "%" + query + "%")
                    || (r.Variant.SupplierBarcode != null && EF.Functions.Like(r.Variant.SupplierBarcode, "%" + query + "%"))
                    || (r.Variant.InternalBarcode != null && EF.Functions.Like(r.Variant.InternalBarcode, "%" + query + "%"))))
            .Take(200)
            .ToList();
        return [.. rows.Select(ToSaleVariant)
            .OrderByDescending(v => v.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)
                || v.Barcode.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                || v.Sku.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Take(maxResults)];
    }

    public SaleReceipt Complete(SaleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        guard.Require(actors.Current, Permission.MakeSale);
        if (DiscountPolicy.Evaluate(actors.Current.Role, request.DiscountPercent, settings.GetDiscounts()) != DiscountDecision.Allowed)
        {
            throw new PermissionDeniedException(AuthorizationError.Denied);
        }

        var settlement = PaymentSettlement.Calculate(request.Totals.Total, request.Payments, request.Rates);
        var profile = settings.GetStore();
        var staffId = session.CurrentUser?.StaffId ?? 0;

        using var context = database.Open();
        var ids = request.Lines.Select(line => CatalogQueries.Id(line.VariantId)).ToList();
        var variants = CatalogQueries.Variants(context).Where(r => ids.Contains(r.Variant.VariantId)).ToDictionary(r => r.Id);
        var baseCurrencyId = AppDatabase.CurrencyId(context, profile.BaseCurrency);
        var methods = context.PaymentMethods.AsNoTracking().ToDictionary(m => m.MethodCode, m => m.PaymentMethodId, StringComparer.OrdinalIgnoreCase);

        var lines = request.Lines.Select(line =>
        {
            var id = CatalogQueries.Id(line.VariantId);
            return new NewSaleLine(id, line.Quantity, Scaled.From(line.UnitPrice), variants.TryGetValue(id, out var row) ? row.CostPrice : 0);
        }).ToList();
        var payments = SavedPayments(request, settlement).Select(payment => new NewPayment(
            methods[payment.Method.ToString()],
            AppDatabase.CurrencyId(context, payment.Currency),
            Scaled.From(payment.Amount),
            Scaled.From(payment.Rate),
            Scaled.From(payment.BaseValue))).ToList();

        var saved = SaleWriter.Complete(context, new NewSale(
            DateTime.Now,
            staffId,
            baseCurrencyId,
            CatalogQueries.DefaultLocationId(context, store),
            Scaled.From(request.DiscountPercent),
            Scaled.From(profile.TaxRate.Percent),
            profile.TaxMode.ToString(),
            Scaled.From(request.Totals.Subtotal),
            Scaled.From(request.Totals.Discount),
            Scaled.From(request.Totals.Tax),
            Scaled.From(request.Totals.Total),
            lines,
            payments));

        // Selling more than is on the shelf is allowed; the owner is told which items need a stock correction.
        foreach (var line in request.Lines)
        {
            var id = CatalogQueries.Id(line.VariantId);
            if (variants.TryGetValue(id, out var row) && StockCheck.UnitsWithoutStock(row.Variant.OnHandQuantity, line.Quantity) > 0)
            {
                notifications.Add(new AppNotification(
                    string.Empty,
                    NotificationKind.SoldWithoutStock,
                    [line.Name],
                    [saved.ReceiptNumber],
                    DateTimeOffset.Now,
                    false,
                    new NotificationTarget(NotificationTargetKind.Article, line.VariantId)));
            }
        }

        return new Estoq.App.Services.SaleReceipt(saved.ReceiptNumber, request.Totals, settlement.Change);
    }

    private static SaleVariant ToSaleVariant(VariantRow row)
    {
        var name = row.VariantText.Length > 0 ? $"{row.Product.ProductName} - {row.VariantText}" : row.Product.ProductName;
        return new SaleVariant(row.ArticleId, name, row.Variant.Sku, row.Barcode, CatalogQueries.Money(row.SellingPrice), Math.Max(0, row.Variant.OnHandQuantity), row.Hex);
    }

    private static List<SalePaymentRecord> SavedPayments(SaleRequest request, PaymentSettlement settlement)
    {
        var payments = request.Payments
            .Where(payment => payment.Amount > 0m)
            .Select(payment => new SalePaymentRecord(payment.Method, payment.Currency, payment.Amount, request.Rates.RateOf(payment.Currency)))
            .ToList();

        // Change is given in cash, so the cash line is what the till keeps.
        var cash = payments.FindLastIndex(payment => PaymentMethods.CanGiveChange(payment.Method));
        if (settlement.Change > 0m && cash >= 0)
        {
            var handedBack = Money.Round(settlement.Change * payments[cash].Rate);
            payments[cash] = payments[cash] with { Amount = Math.Max(0m, payments[cash].Amount - handedBack) };
        }

        return [.. payments.Where(payment => payment.Amount > 0m)];
    }
}
