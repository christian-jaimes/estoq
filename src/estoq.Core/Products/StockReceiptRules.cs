namespace Estoq.Core.Products;

/// <summary>
/// Adding stock to a product that already exists: the variants table shows the total each variant will hold, starting at what is on hand.
/// The total can go up (that difference is received) but never below what is on hand, because taking stock off is a stock adjustment.
/// </summary>
public static class StockReceiptRules
{
    /// <summary>Units received when the table shows <paramref name="entered"/> for a variant holding <paramref name="onHand"/>; null when the total is below what is on hand.</summary>
    public static int? Received(int onHand, int entered) => entered < onHand ? null : entered - onHand;
}
