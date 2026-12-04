using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Stock;

/// <summary>What a stock movement records. Prices are the variant's at the time, scaled by 10,000.</summary>
public sealed record MovementEntry(
    int VariantId,
    string MovementType,
    int ChangeQuantity,
    DateTime CreatedAt,
    int UserId,
    int? LocationId = null,
    int? SaleId = null,
    int? ReturnId = null,
    int? AdjustmentId = null,
    string? Description = null,
    long? CostPrice = null,
    long? SellingPrice = null);

/// <summary>
/// The only writer of stock quantities. Each call appends one movement and updates the variant's cached on-hand
/// quantity in the same unit of work; the caller owns the transaction. Selling never blocks on stock: a variant that
/// goes negative is flagged <c>needs_stock_correction</c> until an adjustment brings it back.
/// </summary>
public static class StockLedger
{
    public static StockMovement Apply(EstoqDbContext context, MovementEntry entry)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entry);

        var variant = context.ProductVariants.Find(entry.VariantId)
            ?? throw new InvalidOperationException($"Variant {entry.VariantId} does not exist.");
        var product = context.Products.AsNoTracking().First(p => p.ProductId == variant.ProductId);

        variant.OnHandQuantity += entry.ChangeQuantity;
        variant.UpdatedAt = entry.CreatedAt;
        if (variant.OnHandQuantity < 0)
        {
            variant.NeedsStockCorrection = true;
        }
        else if (entry.AdjustmentId is not null)
        {
            variant.NeedsStockCorrection = false;
        }

        var movement = new StockMovement
        {
            VariantId = entry.VariantId,
            MovementType = entry.MovementType,
            ChangeQuantity = entry.ChangeQuantity,
            AfterQuantity = variant.OnHandQuantity,
            CostPrice = entry.CostPrice ?? variant.CostPrice ?? product.CostPrice,
            SellingPrice = entry.SellingPrice ?? variant.SellingPrice ?? product.SellingPrice,
            LocationId = entry.LocationId,
            SaleId = entry.SaleId,
            ReturnId = entry.ReturnId,
            AdjustmentId = entry.AdjustmentId,
            MovementDescription = entry.Description,
            UserId = entry.UserId,
            CreatedAt = entry.CreatedAt,
        };
        context.StockMovements.Add(movement);
        return movement;
    }
}
