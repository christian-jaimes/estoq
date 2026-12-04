using Estoq.Core.Roles;
using Estoq.Core.Settings;
using Estoq.Core.SignIn;

namespace Estoq.App.Services;

/// <summary>Result of a sign-in attempt. <see cref="User"/> is set only on success; <see cref="RetryAfter"/> only when locked out.</summary>
public sealed record SignInResult(SignInOutcome Outcome, SessionUser? User = null, TimeSpan RetryAfter = default);

/// <summary>
/// Checks credentials against the staff table (docs/features/sign-in.md). The back end replaces it with the encrypted database.
/// </summary>
public interface IAccountService
{
    /// <summary>
    /// Signs in with a six-digit code alone, or with an email and password. Wrong, unknown and inactive accounts all give
    /// the same <see cref="SignInOutcome.Failed"/>.
    /// </summary>
    SignInResult SignIn(string identifier, string? password);

    /// <summary>Time left before sign-in accepts attempts again; zero when it is open.</summary>
    TimeSpan LockRemaining { get; }

    /// <summary>The active person this code or email belongs to, or null. No password check and no lockout count: only used to get their look ready while they type.</summary>
    Guid? FindStaffId(string identifier);

    /// <summary>Adds the owner created by the setup wizard and returns the new staff id.</summary>
    Guid RegisterOwner(string name, string code, string email, string password);
}

public sealed class CsvAccountService : IAccountService
{
    private readonly IStaffRepository _staff;
    private readonly SignInLockout _lockout = new();

    public CsvAccountService(IStaffRepository staff) => _staff = staff;

    public TimeSpan LockRemaining => _lockout.Remaining;

    public Guid RegisterOwner(string name, string code, string email, string password)
    {
        var owner = new StaffMember(Guid.CreateVersion7(), name.Trim(), email.Trim(), code, UserRole.Owner, AccountStatus.Active);
        _staff.Add(owner, PasswordHasher.Hash(password));
        return owner.Id;
    }

    public Guid? FindStaffId(string identifier)
    {
        var text = identifier?.Trim() ?? string.Empty;
        var record = SignInRules.Classify(text) == IdentifierKind.Email ? _staff.FindByEmail(text) : _staff.FindByCode(text);
        return record?.Member is { Status: AccountStatus.Active } member ? member.Id : null;
    }

    public SignInResult SignIn(string identifier, string? password)
    {
        if (_lockout.IsLocked)
        {
            return new SignInResult(SignInOutcome.LockedOut, RetryAfter: _lockout.Remaining);
        }

        var account = Find(identifier?.Trim() ?? string.Empty, password);
        if (account is null)
        {
            _lockout.RegisterFailure();
            return _lockout.IsLocked
                ? new SignInResult(SignInOutcome.LockedOut, RetryAfter: _lockout.Remaining)
                : new SignInResult(SignInOutcome.Failed);
        }

        _lockout.RegisterSuccess();
        return new SignInResult(SignInOutcome.Success, new SessionUser(account.Name, account.Role, account.Id));
    }

    private StaffMember? Find(string identifier, string? password)
    {
        StaffRecord? record = null;
        switch (SignInRules.Classify(identifier))
        {
            case IdentifierKind.Code:
                record = _staff.FindByCode(identifier);
                break;
            case IdentifierKind.Email:
                record = _staff.FindByEmail(identifier) is { } byEmail && PasswordHasher.Verify(password, byEmail.PasswordHash) ? byEmail : null;
                break;
        }

        return record?.Member is { Status: AccountStatus.Active } member ? member : null;
    }
}
