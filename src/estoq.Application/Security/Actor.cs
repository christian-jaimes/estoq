using Estoq.Core.Roles;

namespace Estoq.UseCases.Security;

/// <summary>The person performing an action: their user identifier and role. Nobody signed in is <see cref="None"/>, which has no access.</summary>
public sealed record Actor(int UserId, string Name, UserRole Role)
{
    /// <summary>Nobody signed in. Every permission check fails for it.</summary>
    public static Actor None { get; } = new(0, string.Empty, UserRole.Cashier);

    public bool IsSignedIn => UserId != 0;
}

/// <summary>A manager or owner who approved one action by typing their six-digit code.</summary>
public sealed record Approver(int UserId, string Name, UserRole Role);

/// <summary>Finds the active manager or owner behind an approval code. Implemented over the users table.</summary>
public interface IApprovalVerifier
{
    /// <summary>The approver for <paramref name="code"/>, or null when the code is unknown, inactive, or not a manager's or owner's.</summary>
    Approver? Verify(string code);
}
