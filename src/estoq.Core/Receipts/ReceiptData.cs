using System.Globalization;
using Estoq.Core.Settings;

namespace Estoq.Core.Receipts;

/// <summary>The store block at the top of the receipt. Every field except the name may be empty and is then left out.</summary>
/// <param name="Country">The country as a display name, resolved by the caller from the store's country code.</param>
public sealed record ReceiptStore(
    string Name,
    string TaxId,
    string Address,
    string City,
    string PostalCode,
    string Country,
    string Phone,
    string Email,
    ReceiptLogo? Logo = null);

/// <summary>One item line. Prices are in the base currency.</summary>
/// <param name="Detail">Colour and size, for example "Beige / M". May be empty.</param>
public sealed record ReceiptItem(string Name, string Detail, string Sku, int Quantity, decimal UnitPrice)
{
    public decimal LineTotal => Sales.Money.Round(UnitPrice * Quantity);
}

/// <summary>One payment. <paramref name="Rate"/> is units of <paramref name="Currency"/> per one base unit (1 for the base currency).</summary>
/// <param name="Method">The payment method as a display name, resolved by the caller.</param>
public sealed record ReceiptPayment(string Method, string Currency, decimal Amount, decimal Rate);

/// <summary>What the total is worth in another accepted currency, at the current rate.</summary>
public sealed record ReceiptRateLine(string Currency, decimal Rate);

/// <summary>Everything the receipt prints, with no text of its own (words come from <see cref="ReceiptLabels"/>).</summary>
/// <param name="ReceiptNumber">The sale number. Also printed as a Code 128 barcode, so Returns can scan it.</param>
/// <param name="TaxIncluded">Prices already contain tax: the tax line is then informational.</param>
/// <param name="Change">Cash handed back; zero prints no change line.</param>
/// <param name="OtherCurrencies">Accepted currencies to show the total in. Empty leaves the section out.</param>
/// <param name="PolicyText">The returns and exchange text of the store. Empty leaves it out.</param>
/// <param name="IsReprint">Marks a re-print so it cannot pass as the original.</param>
public sealed record ReceiptData(
    ReceiptStore Store,
    string ReceiptNumber,
    DateTime SoldAt,
    string Cashier,
    string BaseCurrency,
    IReadOnlyList<ReceiptItem> Lines,
    decimal Subtotal,
    decimal DiscountPercent,
    decimal Discount,
    decimal TaxPercent,
    bool TaxIncluded,
    decimal Tax,
    decimal Total,
    IReadOnlyList<ReceiptPayment> Payments,
    decimal Change,
    IReadOnlyList<ReceiptRateLine> OtherCurrencies,
    string PolicyText = "",
    bool IsReprint = false);

/// <summary>How numbers, dates and currencies are written on a receipt.</summary>
/// <param name="Display">The store's date and time choice (default dd-MM-yyyy).</param>
/// <param name="CurrencySymbol">Maps a currency code to its symbol; null or a missing symbol shows the code.</param>
public sealed record ReceiptOptions(
    ReceiptWidth Width,
    CultureInfo Culture,
    DisplayPreferences Display,
    Func<string, string?>? CurrencySymbol = null)
{
    public static ReceiptOptions Default(ReceiptWidth width) =>
        new(width, CultureInfo.InvariantCulture, DisplayPreferences.Default);

    public string Amount(decimal amount, string currency)
    {
        var symbol = CurrencySymbol?.Invoke(currency);
        var text = Math.Abs(amount).ToString("N2", Culture);
        var sign = amount < 0 ? "-" : string.Empty;
        return string.IsNullOrEmpty(symbol) ? $"{sign}{currency} {text}" : $"{sign}{symbol}{text}";
    }

    public string Number(decimal value, string format = "0.##") => value.ToString(format, Culture);

    /// <summary>The date in the store's format followed by the time with seconds, for example 01-12-2026 22:12:41.</summary>
    public string Timestamp(DateTime value)
    {
        var time = Display.TimeFormat == TimeFormatChoice.Hours12 ? "hh:mm:ss tt" : "HH:mm:ss";
        return value.ToString(Display.DatePattern + " " + time, CultureInfo.InvariantCulture);
    }
}
