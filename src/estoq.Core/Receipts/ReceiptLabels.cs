namespace Estoq.Core.Receipts;

/// <summary>
/// Every word a receipt prints, in the store's language. The app fills it from the resource files, so the layout holds no
/// literal text. Placeholders: {0} is the value, {1}.. as noted per label.
/// </summary>
public sealed record ReceiptLabels(
    string TaxId,
    string Receipt,
    string Date,
    string Cashier,
    string Item,
    string Amount,
    string ItemCount,
    string ItemCountOne,
    string Subtotal,
    string Discount,
    string TaxAdded,
    string TaxIncluded,
    string Total,
    string Payment,
    string Paid,
    string Change,
    string ExchangeRates,
    string RateLine,
    string PolicyHeading,
    string ThankYou,
    string Reprint);
