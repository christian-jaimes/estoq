using Estoq.Core.Roles;

namespace Estoq.UseCases.Security;

/// <summary>
/// The one place services ask "may this person do this?". It applies the matrix of docs/product/roles-and-permissions.md
/// (<see cref="RolePermissions"/>) and, for approval actions, checks a manager's or owner's code. Hiding a control is never enough.
/// </summary>
public sealed class ActionGuard(IApprovalVerifier verifier)
{
    /// <summary>
    /// Checks an action. <c>Yes</c> is allowed. <c>Approve</c> needs <paramref name="approvalCode"/> of an active manager or owner,
    /// who is returned as the approver. <c>No</c>, <c>Own</c> and <c>View</c> do not allow an action (they describe reading).
    /// </summary>
    public Authorization Authorize(Actor actor, Permission permission, string? approvalCode = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsSignedIn)
        {
            return new Authorization(AuthorizationError.NotSignedIn);
        }

        switch (RolePermissions.GetAccess(actor.Role, permission))
        {
            case Access.Yes:
                return Authorization.Allowed;
            case Access.Approve:
                if (string.IsNullOrWhiteSpace(approvalCode))
                {
                    return new Authorization(AuthorizationError.ApprovalRequired);
                }

                // The approver must themselves be allowed the action without approval.
                var approver = verifier.Verify(approvalCode.Trim());
                return approver is not null && RolePermissions.IsAllowed(approver.Role, permission)
                    ? new Authorization(AuthorizationError.None, approver)
                    : new Authorization(AuthorizationError.ApprovalInvalid);
            default:
                return new Authorization(AuthorizationError.Denied);
        }
    }

    /// <summary>Like <see cref="Authorize"/> but throws <see cref="PermissionDeniedException"/> when refused. Returns the approver, if any.</summary>
    public Approver? Require(Actor actor, Permission permission, string? approvalCode = null)
    {
        var result = Authorize(actor, permission, approvalCode);
        return result.IsAllowed ? result.Approver : throw new PermissionDeniedException(result.Error);
    }

    /// <summary>How much of a record set the actor may read: <see cref="Access.Yes"/> whole shop, <see cref="Access.Own"/> own records, <see cref="Access.No"/> none.</summary>
    public static Access ReadScope(Actor actor, Permission permission)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsSignedIn)
        {
            return Access.No;
        }

        return RolePermissions.GetAccess(actor.Role, permission) switch
        {
            Access.Yes or Access.View => Access.Yes,
            Access.Own => Access.Own,
            _ => Access.No,
        };
    }

    /// <summary>True when the actor may see cost prices, margins, stock value and gross profit. Cashiers never do.</summary>
    public static bool CanSeeCosts(Actor actor) =>
        actor.IsSignedIn && RolePermissions.IsAllowed(actor.Role, Permission.SeeCostsAndMargins);
}
