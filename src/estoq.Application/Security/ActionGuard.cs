using Estoq.Core.Roles;
using Estoq.UseCases.Auditing;

namespace Estoq.UseCases.Security;

/// <summary>
/// The one place services ask "may this person do this?". It applies the matrix of docs/product/roles-and-permissions.md
/// (<see cref="RolePermissions"/>) and, for approval actions, checks a manager's or owner's code. Hiding a control is never enough.
/// </summary>
public sealed class ActionGuard(IApprovalVerifier verifier, IAuditWriter? audit = null, TimeProvider? time = null)
{
    /// <summary>Consecutive wrong approval codes by one person before code entry is locked for them.</summary>
    public const int MaxWrongCodes = 5;

    /// <summary>How long code entry stays locked after <see cref="MaxWrongCodes"/> wrong codes.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<int, (int Failures, DateTimeOffset? LockedUntil)> _attempts = [];
    private readonly object _gate = new();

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
                return AuthorizeWithCode(actor, permission, approvalCode);
            default:
                LogDenied(AuditEvents.PermissionDenied, actor, permission, "role_not_allowed");
                return new Authorization(AuthorizationError.Denied);
        }
    }

    /// <summary>How long the person must still wait before they may type an approval code again, or null when entry is open.</summary>
    public TimeSpan? LockoutRemaining(Actor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        lock (_gate)
        {
            return RemainingLocked(actor.UserId);
        }
    }

    private Authorization AuthorizeWithCode(Actor actor, Permission permission, string? approvalCode)
    {
        lock (_gate)
        {
            var remaining = RemainingLocked(actor.UserId);
            if (remaining is not null)
            {
                return new Authorization(AuthorizationError.ApprovalLocked, null, _time.GetUtcNow() + remaining);
            }

            if (string.IsNullOrWhiteSpace(approvalCode))
            {
                return new Authorization(AuthorizationError.ApprovalRequired);
            }

            // The approver must themselves be allowed the action without approval.
            var approver = verifier.Verify(approvalCode.Trim());
            if (approver is not null && RolePermissions.IsAllowed(approver.Role, permission))
            {
                _attempts.Remove(actor.UserId);
                return new Authorization(AuthorizationError.None, approver);
            }

            var failures = _attempts.GetValueOrDefault(actor.UserId).Failures + 1;
            LogDenied(AuditEvents.ApprovalDenied, actor, permission, "invalid_code");
            if (failures < MaxWrongCodes)
            {
                _attempts[actor.UserId] = (failures, null);
                return new Authorization(AuthorizationError.ApprovalInvalid);
            }

            var until = _time.GetUtcNow() + LockoutDuration;
            _attempts[actor.UserId] = (0, until);
            LogDenied(AuditEvents.ApprovalLocked, actor, permission, $"locked_until_utc={until:O}");
            return new Authorization(AuthorizationError.ApprovalLocked, null, until);
        }
    }

    private TimeSpan? RemainingLocked(int userId)
    {
        if (_attempts.TryGetValue(userId, out var state) && state.LockedUntil is { } until)
        {
            var remaining = until - _time.GetUtcNow();
            if (remaining > TimeSpan.Zero)
            {
                return remaining;
            }

            _attempts.Remove(userId);
        }

        return null;
    }

    /// <summary>Records a refused attempt. Never stores the code typed, and never lets a logging failure change the answer.</summary>
    private void LogDenied(string eventType, Actor actor, Permission permission, string reason)
    {
        if (audit is null || !actor.IsSignedIn)
        {
            return;
        }

        try
        {
            audit.Write([new AuditEvent(eventType, "permission", permission.ToString(), null, null, reason, actor.UserId, null, _time.GetUtcNow().UtcDateTime)]);
        }
        catch (Exception)
        {
            // The refusal stands even when the log cannot be written.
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
