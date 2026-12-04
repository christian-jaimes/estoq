namespace Estoq.Infrastructure.Persistence.Entities;

public sealed class Sale
{
    public int SaleId { get; set; }
    /// <summary>Public number such as 000004; unique, generated from <see cref="NumberCounter"/>.</summary>
    public string ReceiptNumber { get; set; } = "";
    public DateTime SoldAt { get; set; }
    public int UserId { get; set; }
    public string Status { get; set; } = "Completed";
    public int CurrencyId { get; set; }
    public long DiscountPercent { get; set; }
    public long TaxPercent { get; set; }
    public string TaxMode { get; set; } = "Excluded";
    public long SubtotalAmount { get; set; }
    public long DiscountAmount { get; set; }
    public long TaxAmount { get; set; }
    public long TotalAmount { get; set; }
    public long RefundedAmount { get; set; }
    public string? VoidReason { get; set; }
    public int? ApproverUserId { get; set; }
    public DateTime? VoidedAt { get; set; }
    public List<SaleItem> Items { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}

public sealed class SaleItem
{
    public int SaleItemId { get; set; }
    public int SaleId { get; set; }
    public int LineNumber { get; set; }
    public int VariantId { get; set; }
    public int Quantity { get; set; }
    public int ReturnedQuantity { get; set; }
    public long UnitPrice { get; set; }
    public long UnitCost { get; set; }
}

public sealed class Payment
{
    public int PaymentId { get; set; }
    public int? SaleId { get; set; }
    public int? ReturnId { get; set; }
    public int PaymentMethodId { get; set; }
    public int CurrencyId { get; set; }
    /// <summary>Amount in the payment currency, scaled by 10,000.</summary>
    public long Amount { get; set; }
    /// <summary>Rate snapshot: currency units per one base unit, scaled by 10,000.</summary>
    public long ExchangeRate { get; set; }
    public long BaseAmount { get; set; }
    public string Direction { get; set; } = "in";
}

public sealed class SaleReturn
{
    public int ReturnId { get; set; }
    public string ReturnNumber { get; set; } = "";
    /// <summary>The original sale; null for a return without a receipt.</summary>
    public int? SaleId { get; set; }
    public int UserId { get; set; }
    public string ReturnType { get; set; } = "refund";
    public string? Reason { get; set; }
    public string? Note { get; set; }
    public long RefundAmount { get; set; }
    public bool IsNoReceipt { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<ReturnItem> Items { get; set; } = [];
}

public sealed class ReturnItem
{
    public int ReturnItemId { get; set; }
    public int ReturnId { get; set; }
    public int VariantId { get; set; }
    /// <summary>The sold line this returns; null for a return without a receipt.</summary>
    public int? SaleItemId { get; set; }
    public int ReturnQuantity { get; set; }
    public long UnitPrice { get; set; }
}

/// <summary>Append-only log of audited changes. Database triggers reject updates and deletes.</summary>
public sealed class AuditLog
{
    public long AuditLogId { get; set; }
    public string EventType { get; set; } = "";
    public string? EntityName { get; set; }
    public string? EntityKey { get; set; }
    public string? FieldName { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public int? UserId { get; set; }
    public int? ApproverUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Notification
{
    public int NotificationId { get; set; }
    public string NotificationKind { get; set; } = "";
    public string Tone { get; set; } = "";
    public string? TitleArguments { get; set; }
    public string? DetailArguments { get; set; }
    public string? TargetKind { get; set; }
    public string? TargetKey { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}
