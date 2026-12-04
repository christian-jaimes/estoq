using System.Globalization;
using Estoq.UseCases.Auditing;
using Estoq.Core.Movements;
using Estoq.Infrastructure.Auditing;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Sales;

/// <summary>
/// Sales, returns and voids. Each public method is exactly one transaction: the sale or return, its lines,
/// payments, stock movements, cached quantities and the receipt/return number commit together or not at all.
/// Run on a background thread, never on the UI thread.
/// </summary>
public static class SaleWriter
{
    public static SaleReceipt Complete(EstoqDbContext context, NewSale sale)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sale);
        if (sale.Lines.Count == 0)
        {
            throw new ArgumentException("A sale needs at least one line.", nameof(sale));
        }

        using var transaction = context.Database.BeginTransaction();
        var entity = new Sale
        {
            ReceiptNumber = NumberSequence.NextReceipt(context),
            SoldAt = sale.SoldAt,
            UserId = sale.UserId,
            Status = "Completed",
            CurrencyId = sale.CurrencyId,
            DiscountPercent = sale.DiscountPercent,
            TaxPercent = sale.TaxPercent,
            TaxMode = sale.TaxMode,
            SubtotalAmount = sale.SubtotalAmount,
            DiscountAmount = sale.DiscountAmount,
            TaxAmount = sale.TaxAmount,
            TotalAmount = sale.TotalAmount,
        };
        var line = 0;
        foreach (var item in sale.Lines)
        {
            entity.Items.Add(new SaleItem
            {
                LineNumber = ++line,
                VariantId = item.VariantId,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice,
                UnitCost = item.UnitCost,
            });
        }

        foreach (var payment in sale.Payments)
        {
            entity.Payments.Add(ToPayment(payment, "in"));
        }

        context.Sales.Add(entity);
        context.SaveChanges();

        foreach (var item in sale.Lines)
        {
            StockLedger.Apply(context, new MovementEntry(
                item.VariantId, MovementKinds.Code(MovementKind.Sale), -item.Quantity, sale.SoldAt, sale.UserId,
                sale.LocationId, SaleId: entity.SaleId, CostPrice: item.UnitCost, SellingPrice: item.UnitPrice));
        }

        context.SaveChanges();
        transaction.Commit();
        return new SaleReceipt(entity.SaleId, entity.ReceiptNumber);
    }

    public static ReturnReceipt Return(EstoqDbContext context, NewReturn request)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        using var transaction = context.Database.BeginTransaction();
        Sale? sale = null;
        if (request.SaleId is { } saleId)
        {
            sale = context.Sales.Include(s => s.Items).FirstOrDefault(s => s.SaleId == saleId)
                ?? throw new InvalidOperationException($"Sale {saleId} does not exist.");
            if (sale.Status == "Voided")
            {
                throw new InvalidOperationException("A voided sale cannot be returned.");
            }
        }

        var entity = new SaleReturn
        {
            ReturnNumber = NumberSequence.NextReturn(context),
            SaleId = sale?.SaleId,
            UserId = request.UserId,
            ReturnType = request.ReturnType,
            Reason = request.Reason,
            Note = request.Note,
            RefundAmount = request.RefundAmount,
            IsNoReceipt = sale is null,
            CreatedAt = request.CreatedAt,
        };
        foreach (var returned in request.Lines)
        {
            if (returned.Quantity <= 0)
            {
                throw new InvalidOperationException("A returned line needs a positive quantity.");
            }

            SaleItem? item = null;
            if (sale is not null)
            {
                var remaining = returned.Quantity;
                foreach (var candidate in sale.Items.Where(i => i.VariantId == returned.VariantId))
                {
                    var take = Math.Min(remaining, candidate.Quantity - candidate.ReturnedQuantity);
                    candidate.ReturnedQuantity += take;
                    remaining -= take;
                    item ??= candidate;
                }

                if (remaining > 0)
                {
                    throw new InvalidOperationException("More units returned than were sold.");
                }
            }

            entity.Items.Add(new ReturnItem
            {
                VariantId = returned.VariantId,
                SaleItemId = item?.SaleItemId,
                ReturnQuantity = returned.Quantity,
                UnitPrice = returned.UnitPrice,
            });
        }

        context.Returns.Add(entity);
        context.SaveChanges();

        foreach (var payment in request.Refunds)
        {
            var refund = ToPayment(payment, "refund");
            refund.ReturnId = entity.ReturnId;
            context.Payments.Add(refund);
        }

        // The balance a customer pays on an exchange comes in against the same return.
        foreach (var payment in request.BalancePayments ?? [])
        {
            var received = ToPayment(payment, "in");
            received.ReturnId = entity.ReturnId;
            context.Payments.Add(received);
        }

        var movements = new List<StockMovement>();
        foreach (var returned in request.Lines)
        {
            movements.Add(StockLedger.Apply(context, new MovementEntry(
                returned.VariantId, MovementKinds.Code(MovementKind.Return), returned.Quantity, request.CreatedAt, request.UserId,
                request.LocationId, SaleId: sale?.SaleId, ReturnId: entity.ReturnId,
                Description: request.Reason, CostPrice: returned.UnitCost, SellingPrice: returned.UnitPrice)));
        }

        // Exchange items join the original sale, so they can be returned or exchanged later like any item of it.
        foreach (var added in request.ExchangeItems)
        {
            if (sale is not null)
            {
                var existing = sale.Items.FirstOrDefault(i => i.VariantId == added.VariantId && i.UnitPrice == added.UnitPrice);
                if (existing is not null)
                {
                    existing.Quantity += added.Quantity;
                }
                else
                {
                    sale.Items.Add(new SaleItem
                    {
                        LineNumber = sale.Items.Count == 0 ? 1 : sale.Items.Max(i => i.LineNumber) + 1,
                        VariantId = added.VariantId,
                        Quantity = added.Quantity,
                        UnitPrice = added.UnitPrice,
                        UnitCost = added.UnitCost,
                    });
                }
            }

            movements.Add(StockLedger.Apply(context, new MovementEntry(
                added.VariantId, MovementKinds.Code(MovementKind.Sale), -added.Quantity, request.CreatedAt, request.UserId,
                request.LocationId, SaleId: sale?.SaleId, ReturnId: entity.ReturnId,
                CostPrice: added.UnitCost, SellingPrice: added.UnitPrice)));
        }

        if (sale is not null)
        {
            sale.RefundedAmount += request.RefundAmount;
            sale.SubtotalAmount += request.ExchangeSubtotal;
            sale.TaxAmount += request.ExchangeTax;
            sale.TotalAmount += request.ExchangeTotal;
            sale.Status = sale.Items.Count > 0 && sale.Items.All(i => i.ReturnedQuantity >= i.Quantity) ? "Returned" : "Completed";
        }

        var kind = request.ReturnType == "exchange" ? AuditEvents.SaleExchanged : AuditEvents.SaleReturned;
        var at = request.CreatedAt.ToUniversalTime();
        AuditWriter.Add(context,
        [
            new AuditEvent(kind, "returns", entity.ReturnNumber, "sale", null, sale?.ReceiptNumber ?? "no receipt", request.UserId, null, at),
            new AuditEvent(kind, "returns", entity.ReturnNumber, "refund_amount", null, Scaled.ToDecimal(request.RefundAmount).ToString("0.####", CultureInfo.InvariantCulture), request.UserId, null, at),
        ]);
        context.SaveChanges();
        transaction.Commit();
        return new ReturnReceipt(entity.ReturnId, entity.ReturnNumber, movements.Count > 0 ? movements[0].MovementId : 0);
    }

    /// <summary>Voids a sale and puts every unreturned unit back on the shelf. The voided sale stays in the history.</summary>
    public static void Void(
        EstoqDbContext context, int saleId, int userId, int approverUserId, string reason, DateTime voidedAt, int? locationId)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var transaction = context.Database.BeginTransaction();
        var sale = context.Sales.Include(s => s.Items).FirstOrDefault(s => s.SaleId == saleId)
            ?? throw new InvalidOperationException($"Sale {saleId} does not exist.");
        if (sale.Status != "Completed")
        {
            throw new InvalidOperationException("Only a completed sale can be voided.");
        }

        sale.Status = "Voided";
        sale.VoidReason = reason;
        sale.ApproverUserId = approverUserId;
        sale.VoidedAt = voidedAt;
        foreach (var item in sale.Items)
        {
            StockLedger.Apply(context, new MovementEntry(
                item.VariantId, MovementKinds.Code(MovementKind.Return), item.Quantity - item.ReturnedQuantity, voidedAt,
                userId, locationId, SaleId: sale.SaleId, Description: "Voided sale",
                CostPrice: item.UnitCost, SellingPrice: item.UnitPrice));
        }

        context.AuditLogs.Add(new AuditLog
        {
            EventType = "sale_voided",
            EntityName = "sales",
            EntityKey = sale.SaleId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FieldName = "status",
            OldValue = "Completed",
            NewValue = "Voided",
            UserId = userId,
            ApproverUserId = approverUserId,
            CreatedAt = voidedAt,
        });
        context.SaveChanges();
        transaction.Commit();
    }

    private static Payment ToPayment(NewPayment payment, string direction) => new()
    {
        PaymentMethodId = payment.PaymentMethodId,
        CurrencyId = payment.CurrencyId,
        Amount = payment.Amount,
        ExchangeRate = payment.ExchangeRate,
        BaseAmount = payment.BaseAmount,
        Direction = direction,
    };
}
