using System.Globalization;
using Estoq.UseCases.Auditing;
using Estoq.Core.Movements;
using Estoq.Infrastructure.Auditing;
using Estoq.Core.Stock;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;

namespace Estoq.Infrastructure.Stock;

public sealed record AdjustmentEntry(int VariantId, int ChangeQuantity);

/// <summary>A stock adjustment: several variants, one type and reason for all (decision 25).</summary>
public static class AdjustmentWriter
{
    public static int Record(
        EstoqDbContext context,
        AdjustmentType type,
        string? reason,
        string? notes,
        int userId,
        DateTime createdAt,
        int? locationId,
        IReadOnlyList<AdjustmentEntry> lines,
        string? description = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            throw new ArgumentException("An adjustment needs at least one line.", nameof(lines));
        }

        using var transaction = context.Database.BeginTransaction();
        var adjustment = new StockAdjustment
        {
            AdjustmentType = TypeCode(type),
            Reason = reason,
            Notes = notes,
            UserId = userId,
            CreatedAt = createdAt,
        };
        context.StockAdjustments.Add(adjustment);
        context.SaveChanges();

        var movementType = MovementKinds.Code(MovementKindOf(type));
        foreach (var line in lines)
        {
            StockLedger.Apply(context, new MovementEntry(
                line.VariantId, movementType, line.ChangeQuantity, createdAt, userId, locationId,
                AdjustmentId: adjustment.AdjustmentId, Description: description));
        }

        AuditWriter.Add(context,
        [
            new AuditEvent(
                AuditEvents.StockAdjusted, "stock_adjustments", adjustment.AdjustmentId.ToString(CultureInfo.InvariantCulture),
                TypeCode(type), null,
                $"{lines.Count} variants, net {lines.Sum(line => line.ChangeQuantity):+#;-#;0}" + (string.IsNullOrWhiteSpace(reason) ? string.Empty : $", {reason}"),
                userId, null, createdAt.ToUniversalTime()),
        ]);
        context.SaveChanges();
        transaction.Commit();
        return adjustment.AdjustmentId;
    }

    private static string TypeCode(AdjustmentType type) => type switch
    {
        AdjustmentType.Recount => "recount",
        AdjustmentType.SoldWithoutStock => "sold_without_stock",
        AdjustmentType.Damaged => "damaged",
        AdjustmentType.Lost => "lost",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static MovementKind MovementKindOf(AdjustmentType type) => type switch
    {
        AdjustmentType.Recount => MovementKind.Recount,
        AdjustmentType.SoldWithoutStock => MovementKind.Correction,
        AdjustmentType.Damaged => MovementKind.Damaged,
        AdjustmentType.Lost => MovementKind.Lost,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}
