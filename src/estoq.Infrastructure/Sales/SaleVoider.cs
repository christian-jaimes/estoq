using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Sales;

/// <summary>Why a void was refused. <see cref="None"/> means the sale is voided.</summary>
public enum VoidError
{
    None,
    NotAllowed,
    ApprovalRequired,
    ApprovalInvalid,

    /// <summary>Too many wrong approval codes in a row; code entry is locked for a few minutes.</summary>
    ApprovalLocked,
    ReasonRequired,
    SaleNotFound,

    /// <summary>Only a sale from today (local date) can be voided; older sales go through returns.</summary>
    NotSameDay,

    /// <summary>Already voided, or returned (in part or in full).</summary>
    NotVoidable,
}

/// <summary>
/// Voids a sale (docs/features/returns-and-voids.md). Managers and owners void on their own; a cashier needs a manager's or owner's six-digit
/// code, which is recorded as the approver on the sale and in the audit log. Same day only, reason required, one transaction.
/// </summary>
public static class SaleVoider
{
    public static VoidError Void(
        EstoqDbContext context, ActionGuard guard, Actor actor, string receiptNumber, string reason,
        string? approvalCode, DateTime nowLocal, int? locationId)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(actor);

        var access = guard.Authorize(actor, Permission.VoidSale, approvalCode);
        if (!access.IsAllowed)
        {
            return access.Error switch
            {
                AuthorizationError.ApprovalRequired => VoidError.ApprovalRequired,
                AuthorizationError.ApprovalInvalid => VoidError.ApprovalInvalid,
                AuthorizationError.ApprovalLocked => VoidError.ApprovalLocked,
                _ => VoidError.NotAllowed,
            };
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return VoidError.ReasonRequired;
        }

        var sale = context.Sales.AsNoTracking()
            .Where(s => s.ReceiptNumber == receiptNumber)
            .Select(s => new { s.SaleId, s.SoldAt, s.Status })
            .FirstOrDefault();
        if (sale is null)
        {
            return VoidError.SaleNotFound;
        }

        if (sale.Status != "Completed")
        {
            return VoidError.NotVoidable;
        }

        if (sale.SoldAt.ToLocalTime().Date != nowLocal.Date)
        {
            return VoidError.NotSameDay;
        }

        // A manager or owner who voids on their own is their own approver.
        var approverId = access.ApproverUserId ?? actor.UserId;
        SaleWriter.Void(context, sale.SaleId, actor.UserId, approverId, reason.Trim(), DateTime.UtcNow, locationId);
        return VoidError.None;
    }
}
