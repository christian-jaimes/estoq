using Estoq.Core.Receipts;

namespace Estoq.Core.Tests;

/// <summary>A sample sale and the two label sets, shared by the receipt tests and the preview in docs/features/receipts.md.</summary>
internal static class ReceiptSamples
{
    public static ReceiptLabels English { get; } = new(
        TaxId: "Tax ID", Receipt: "Receipt", Date: "Date", Cashier: "Cashier", Item: "Item", Amount: "Amount",
        ItemCount: "{0} items", ItemCountOne: "1 item", Subtotal: "Subtotal", Discount: "Discount ({0}%)", TaxAdded: "Tax ({0}%)",
        TaxIncluded: "Tax ({0}%) included", Total: "Total", Payment: "Payment", Paid: "Paid", Change: "Change",
        ExchangeRates: "Total in other currencies", RateLine: "1 {0} = {1} {2}", PolicyHeading: "Returns & exchanges",
        ThankYou: "Thank you for your visit", Reprint: "Reprint");

    public static ReceiptLabels Spanish { get; } = new(
        TaxId: "RIF", Receipt: "Recibo", Date: "Fecha", Cashier: "Cajero", Item: "Artículo", Amount: "Importe",
        ItemCount: "{0} artículos", ItemCountOne: "1 artículo", Subtotal: "Subtotal", Discount: "Descuento ({0} %)", TaxAdded: "Impuesto ({0} %)",
        TaxIncluded: "Impuesto ({0} %) incluido", Total: "Total", Payment: "Pago", Paid: "Pagado", Change: "Cambio",
        ExchangeRates: "Total en otras monedas", RateLine: "1 {0} = {1} {2}", PolicyHeading: "Cambios y devoluciones",
        ThankYou: "Gracias por su visita", Reprint: "Copia");

    public static string? Symbol(string code) => code switch { "USD" => "$", "EUR" => "€", _ => null };

    public static ReceiptData Sale(bool taxIncluded = false, bool reprint = false, string storeName = "Maison Vera", string policy = "Returns and exchanges within 30 days with this receipt and the original tags.") => new(
        new ReceiptStore(storeName, "J-12345678-9", "Av. Libertador 123", "Caracas", "1010", "Venezuela", "+58 212 555 0142", "hola@maisonvera.com"),
        "000123",
        new DateTime(2026, 12, 1, 22, 12, 41),
        "Camila R.",
        "USD",
        [
            new ReceiptItem("Cashmere scarf", "Beige / M", "CSH-0012-BG-M", 2, 29.99m),
            new ReceiptItem("Leather card holder", "Black", "LCH-0003-BK", 1, 45.00m),
            new ReceiptItem("Silk tie", string.Empty, "SLK-0101", 1, 18.50m),
        ],
        Subtotal: 123.48m,
        DiscountPercent: 10m,
        Discount: 12.35m,
        TaxPercent: 16m,
        TaxIncluded: taxIncluded,
        Tax: taxIncluded ? 15.33m : 17.78m,
        Total: taxIncluded ? 111.13m : 128.91m,
        [new ReceiptPayment("Cash", "USD", 60.00m, 1m), new ReceiptPayment("Card", "EUR", 63.40m, 0.92m)],
        Change: 0m,
        [new ReceiptRateLine("EUR", 0.92m)],
        policy,
        reprint);

    public static ReceiptOptions Options(ReceiptWidth width) =>
        new(width, System.Globalization.CultureInfo.InvariantCulture, Estoq.Core.Settings.DisplayPreferences.Default, Symbol);
}
