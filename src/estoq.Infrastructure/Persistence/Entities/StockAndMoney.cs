namespace Estoq.Infrastructure.Persistence.Entities;

public sealed class StockAdjustment
{
    public int AdjustmentId { get; set; }
    public string AdjustmentType { get; set; } = "";
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public int UserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A stock fact. Append-only: database triggers reject updates and deletes.</summary>
public sealed class StockMovement
{
    public long MovementId { get; set; }
    public int VariantId { get; set; }
    public string MovementType { get; set; } = "";
    public int ChangeQuantity { get; set; }
    /// <summary>On-hand quantity right after this movement.</summary>
    public int AfterQuantity { get; set; }
    public long CostPrice { get; set; }
    public long SellingPrice { get; set; }
    public int? LocationId { get; set; }
    public int? SaleId { get; set; }
    public int? ReturnId { get; set; }
    public int? AdjustmentId { get; set; }
    public string? MovementDescription { get; set; }
    public int UserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Currency
{
    public int CurrencyId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class PaymentMethod
{
    public int PaymentMethodId { get; set; }
    public string MethodCode { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A recorded rate, units of the currency per one base unit scaled by 10,000. Append-only.</summary>
public sealed class ExchangeRate
{
    public int RateId { get; set; }
    public int CurrencyId { get; set; }
    public long RateToBase { get; set; }
    public DateTime EffectiveAt { get; set; }
    public int UserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Gap-free counter for receipt and return numbers, incremented inside the sale or return transaction.</summary>
public sealed class NumberCounter
{
    public string CounterName { get; set; } = "";
    public long LastValue { get; set; }
}
