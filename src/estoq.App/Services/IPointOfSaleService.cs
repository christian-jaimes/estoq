using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>A sellable variant as the till sees it. The price is in the base currency.</summary>
public sealed record SaleVariant(
    string VariantId,
    string Name,
    string Sku,
    string Barcode,
    decimal UnitPrice,
    int OnHand,
    string? Hex = null,
    string? ThumbnailFile = null,
    string Initial = "")
{
    /// <summary>True when the variant has a colour to show as a dot on its picture.</summary>
    public bool HasColour => Hex is { Length: 7 };
}

/// <summary>The store settings the till reads: currencies and rates, tax, discount rules (docs/features/point-of-sale.md).</summary>
public sealed record SaleSettings(
    ExchangeRates Rates,
    IReadOnlyList<string> Currencies,
    TaxRate TaxRate,
    TaxMode TaxMode,
    DiscountSettings Discounts);

/// <summary>Everything a completed sale saves. Rates are snapshotted so the sale never changes when rates do.</summary>
public sealed record SaleRequest(
    IReadOnlyList<CartLine> Lines,
    decimal DiscountPercent,
    SaleTotals Totals,
    IReadOnlyList<PaymentLine> Payments,
    ExchangeRates Rates);

/// <summary>What the till shows after a sale is saved.</summary>
public sealed record SaleReceipt(string SaleNumber, SaleTotals Totals, decimal Change);

/// <summary>
/// Catalog, settings and saving for the point of sale. The CSV implementation reads the dummy data files;
/// the back end replaces it with one that saves the sale, items, payments and stock movements in one transaction.
/// </summary>
public interface IPointOfSaleService
{
    /// <summary>The signed-in user's role.</summary>
    UserRole CurrentRole { get; }

    SaleSettings GetSettings();

    /// <summary>Completed payment counts by method, used to put the store's most common methods first.</summary>
    IReadOnlyDictionary<PaymentMethod, int> GetPaymentMethodUsage();

    /// <summary>The variant whose internal or supplier barcode, or SKU, equals <paramref name="code"/>.</summary>
    SaleVariant? FindByCode(string code);

    /// <summary>Variants whose name or SKU contains <paramref name="text"/>, best matches first.</summary>
    IReadOnlyList<SaleVariant> Search(string text, int maxResults);

    SaleReceipt Complete(SaleRequest request);
}
