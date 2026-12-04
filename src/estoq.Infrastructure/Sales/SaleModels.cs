namespace Estoq.Infrastructure.Sales;

/// <summary>One line of a sale being completed. Prices scaled by 10,000 in the base currency.</summary>
public sealed record NewSaleLine(int VariantId, int Quantity, long UnitPrice, long UnitCost);

/// <summary>A payment. <c>Amount</c> is in the payment currency; <c>ExchangeRate</c> is units per one base unit, both scaled by 10,000.</summary>
public sealed record NewPayment(int PaymentMethodId, int CurrencyId, long Amount, long ExchangeRate, long BaseAmount);

/// <summary>Everything the till knows when the cashier completes a sale. Totals are decided by Core rules, not here.</summary>
public sealed record NewSale(
    DateTime SoldAt,
    int UserId,
    int CurrencyId,
    int? LocationId,
    long DiscountPercent,
    long TaxPercent,
    string TaxMode,
    long SubtotalAmount,
    long DiscountAmount,
    long TaxAmount,
    long TotalAmount,
    IReadOnlyList<NewSaleLine> Lines,
    IReadOnlyList<NewPayment> Payments);

/// <summary>A unit coming back. For a sale-based return it is matched to the sold line with the same variant.</summary>
public sealed record NewReturnLine(int VariantId, int Quantity, long UnitPrice, long UnitCost);

/// <summary>
/// A refund or exchange. <c>SaleId</c> is null for a return without a receipt. Exchange items are added to the original sale
/// (or booked as stock out when there is none); the three delta amounts are what they add to that sale's totals.
/// </summary>
public sealed record NewReturn(
    int? SaleId,
    int UserId,
    DateTime CreatedAt,
    string ReturnType,
    string? Reason,
    string? Note,
    long RefundAmount,
    int? LocationId,
    IReadOnlyList<NewReturnLine> Lines,
    IReadOnlyList<NewSaleLine> ExchangeItems,
    long ExchangeSubtotal,
    long ExchangeTax,
    long ExchangeTotal,
    IReadOnlyList<NewPayment> Refunds,
    IReadOnlyList<NewPayment>? BalancePayments = null);

public sealed record SaleReceipt(int SaleId, string ReceiptNumber);

public sealed record ReturnReceipt(int ReturnId, string ReturnNumber, long FirstMovementId);
