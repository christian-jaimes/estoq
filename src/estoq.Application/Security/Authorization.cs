namespace Estoq.UseCases.Security;

/// <summary>Why an action was not allowed.</summary>
public enum AuthorizationError
{
    None,

    /// <summary>Nobody is signed in.</summary>
    NotSignedIn,

    /// <summary>The role has no access to the action.</summary>
    Denied,

    /// <summary>A manager or owner must approve; no code was given.</summary>
    ApprovalRequired,

    /// <summary>A code was given but it does not belong to an active manager or owner.</summary>
    ApprovalInvalid,

    /// <summary>Too many wrong codes in a row; code entry is locked until <see cref="Authorization.LockedUntilUtc"/>.</summary>
    ApprovalLocked,
}

/// <summary>The outcome of a permission check. When an approver signed off, they are recorded in <see cref="Approver"/>.</summary>
public sealed record Authorization(AuthorizationError Error, Approver? Approver = null, DateTimeOffset? LockedUntilUtc = null)
{
    public bool IsAllowed => Error == AuthorizationError.None;

    public static Authorization Allowed { get; } = new(AuthorizationError.None);

    /// <summary>The approver's user identifier, or null when nobody approved.</summary>
    public int? ApproverUserId => Approver?.UserId;
}

/// <summary>Thrown by services when an action is refused. The screen shows a plain message from <see cref="Error"/>; it is never a crash path for expected denials.</summary>
public sealed class PermissionDeniedException(AuthorizationError error)
    : InvalidOperationException($"Action not allowed: {error}.")
{
    public AuthorizationError Error { get; } = error;
}
