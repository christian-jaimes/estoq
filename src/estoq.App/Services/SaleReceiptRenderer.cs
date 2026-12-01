using System.Globalization;
using Estoq.Core.Receipts;
using Estoq.Core.Sales;
using Estoq.Core.Settings;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>
/// Builds the universal receipt (docs/features/receipts.md) from what the app knows: the store profile, the cashier,
/// the sale, the store's date format and language. The layout itself lives in estoq.Core/Receipts.
/// </summary>
public interface ISaleReceiptRenderer
{
    /// <summary>The receipt of a sale the point of sale just saved.</summary>
    ReceiptData Compose(string receiptNumber, DateTime soldAt, string cashier, SaleRequest sale, decimal change, bool isReprint);

    /// <summary>The receipt of a sale from the Sales history.</summary>
    ReceiptData Compose(SaleRecord sale, string baseCurrency, bool isReprint);

    /// <summary>Plain monospace text, for the debug output, a preview or a text-only printer.</summary>
    string RenderText(ReceiptData receipt, ReceiptWidth width);

    /// <summary>ESC/POS bytes ready for a thermal printer.</summary>
    byte[] RenderEscPos(ReceiptData receipt, ReceiptWidth width);
}

public sealed class SaleReceiptRenderer : ISaleReceiptRenderer
{
    private readonly ISettingsService _settings;
    private readonly ILocalizer _localizer;

    public SaleReceiptRenderer(ISettingsService settings, ILocalizer localizer)
    {
        _settings = settings;
        _localizer = localizer;
    }

    public ReceiptData Compose(string receiptNumber, DateTime soldAt, string cashier, SaleRequest sale, decimal change, bool isReprint)
    {
        var store = _settings.GetStore();
        var items = sale.Lines
            .Select(line => new ReceiptItem(line.Name, string.Empty, line.Sku, line.Quantity, line.UnitPrice))
            .ToList();
        var payments = sale.Payments
            .Select(payment => new ReceiptPayment(
                _localizer[$"Pos_Method_{payment.Method}"], payment.Currency, payment.Amount, sale.Rates.RateOf(payment.Currency)))
            .ToList();
        var others = store.AcceptedCurrencies
            .Where(code => sale.Rates.Supports(code))
            .Select(code => new ReceiptRateLine(code, sale.Rates.RateOf(code)))
            .ToList();

        return Build(
            store, receiptNumber, soldAt, cashier, items, sale.Totals, sale.DiscountPercent, store.TaxRate.Percent,
            payments, change, others, isReprint);
    }

    public ReceiptData Compose(SaleRecord sale, string baseCurrency, bool isReprint)
    {
        var store = _settings.GetStore();
        var items = sale.Lines
            .Select(line => new ReceiptItem(line.Name, line.Variant, line.Sku, line.Quantity, line.UnitPrice))
            .ToList();
        var payments = sale.Payments
            .Select(payment => new ReceiptPayment(_localizer[$"Pos_Method_{payment.Method}"], payment.Currency, payment.Amount, payment.Rate))
            .ToList();
        var paidInBase = sale.Payments.Sum(payment => payment.BaseValue);
        var change = Math.Max(0m, Money.Round(paidInBase - sale.Totals.Total));

        // The rates of the day are snapshotted on the payments, so only currencies the customer used can be shown.
        var others = sale.Payments
            .Where(payment => !string.Equals(payment.Currency, baseCurrency, StringComparison.OrdinalIgnoreCase))
            .GroupBy(payment => payment.Currency)
            .Select(group => new ReceiptRateLine(group.Key, group.First().Rate))
            .ToList();

        return Build(store, sale.ReceiptNumber, sale.SoldAt, sale.Staff, items, sale.Totals, sale.DiscountPercent, sale.TaxPercent, payments, change, others, isReprint);
    }

    public string RenderText(ReceiptData receipt, ReceiptWidth width) =>
        ReceiptLayout.RenderText(receipt, Labels(), Options(width));

    public byte[] RenderEscPos(ReceiptData receipt, ReceiptWidth width) =>
        EscPosEncoder.Encode(ReceiptLayout.Build(receipt, Labels(), Options(width)), receipt.Store.Logo);

    private ReceiptData Build(
        StoreProfile store,
        string number,
        DateTime soldAt,
        string cashier,
        IReadOnlyList<ReceiptItem> items,
        SaleTotals totals,
        decimal discountPercent,
        decimal taxPercent,
        IReadOnlyList<ReceiptPayment> payments,
        decimal change,
        IReadOnlyList<ReceiptRateLine> others,
        bool isReprint) => new(
            new ReceiptStore(store.Name, store.TaxId, store.Address, store.City, store.PostalCode, CountryName(store.CountryCode), store.Phone, store.Email),
            number,
            soldAt,
            cashier,
            store.BaseCurrency,
            items,
            totals.Subtotal,
            discountPercent,
            totals.Discount,
            taxPercent,
            store.TaxMode == TaxMode.Included,
            totals.Tax,
            totals.Total,
            payments,
            change,
            others,
            _localizer["Receipt_Policy"],
            isReprint);

    private ReceiptOptions Options(ReceiptWidth width) => new(
        width,
        _localizer.Culture,
        _settings.GetPreferences(),
        code => string.Equals(CurrencyFormat.Symbol(code), code, StringComparison.OrdinalIgnoreCase) ? null : CurrencyFormat.Symbol(code));

    private ReceiptLabels Labels() => new(
        TaxId: _localizer["Receipt_TaxId"],
        Receipt: _localizer["Receipt_Receipt"],
        Date: _localizer["Receipt_Date"],
        Cashier: _localizer["Receipt_Cashier"],
        Item: _localizer["Receipt_Item"],
        Amount: _localizer["Receipt_Amount"],
        ItemCount: _localizer["Receipt_ItemCount"],
        ItemCountOne: _localizer["Receipt_ItemCountOne"],
        Subtotal: _localizer["Receipt_Subtotal"],
        Discount: _localizer["Receipt_Discount"],
        TaxAdded: _localizer["Receipt_TaxAdded"],
        TaxIncluded: _localizer["Receipt_TaxIncluded"],
        Total: _localizer["Receipt_Total"],
        Payment: _localizer["Receipt_Payment"],
        Paid: _localizer["Receipt_Paid"],
        Change: _localizer["Receipt_Change"],
        ExchangeRates: _localizer["Receipt_ExchangeRates"],
        RateLine: _localizer["Receipt_RateLine"],
        PolicyHeading: _localizer["Receipt_PolicyHeading"],
        ThankYou: _localizer["Receipt_ThankYou"],
        Reprint: _localizer["Receipt_Reprint"]);

    private string CountryName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        try
        {
            return new RegionInfo(code).DisplayName;
        }
        catch (ArgumentException)
        {
            return code;
        }
    }
}
