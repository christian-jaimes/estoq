using Estoq.Core.Roles;
using Estoq.Core.Settings;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>A staff account as stored: the person, the password hash (empty when there is none) and the profile photo.</summary>
public sealed record StaffRecord(StaffMember Member, string PasswordHash, string? PhotoPath);

/// <summary>
/// The one table of people. Sign-in, Settings > Staff, the account section, sales, movements and the audit trail all read it, so a person
/// is the same everywhere. The back end replaces it with the users table (docs/technical/data-model.md).
/// </summary>
public interface IStaffRepository
{
    IReadOnlyList<StaffRecord> All();

    IReadOnlyList<StaffMember> Members();

    StaffRecord? Find(int id);

    StaffRecord? FindByCode(string code);

    StaffRecord? FindByEmail(string email);

    /// <summary>The person's full name, or an empty string when nobody has this id (rows older than the staff table).</summary>
    string NameOf(int id);

    /// <summary>The person's full name from the id text stored in another table; empty when it is blank or unknown.</summary>

    /// <summary>True once an owner exists; decides between the setup wizard and sign-in.</summary>
    bool HasOwner { get; }

    /// <summary>Saves the staff list as the directory left it. Passwords and photos of people already stored are kept.</summary>
    void ReplaceMembers(IReadOnlyList<StaffMember> members);

    /// <summary>Adds a person, with the password hash when they sign in with an email.</summary>
    int Add(StaffMember member, string passwordHash);

    void SetPasswordHash(int id, string hash);

    void SetPhoto(int id, string? path);
}

public sealed class DbStaffRepository(IAppDatabase database) : IStaffRepository
{
    public bool HasOwner
    {
        get
        {
            using var context = database.Open();
            return context.Users.Any(user => user.Role == "Owner");
        }
    }

    public IReadOnlyList<StaffRecord> All()
    {
        using var context = database.Open();
        return [.. context.Users.AsNoTracking().OrderBy(user => user.UserId).AsEnumerable().Select(ToRecord)];
    }

    public IReadOnlyList<StaffMember> Members() => [.. All().Select(record => record.Member)];

    public StaffRecord? Find(int id)
    {
        using var context = database.Open();
        var user = context.Users.AsNoTracking().FirstOrDefault(u => u.UserId == id);
        return user is null ? null : ToRecord(user);
    }

    public StaffRecord? FindByCode(string code)
    {
        using var context = database.Open();
        var user = context.Users.AsNoTracking().FirstOrDefault(u => u.UserCode == code);
        return user is null ? null : ToRecord(user);
    }

    public StaffRecord? FindByEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        using var context = database.Open();
        var user = context.Users.AsNoTracking().FirstOrDefault(u => u.Email == email.Trim());
        return user is null ? null : ToRecord(user);
    }

    public string NameOf(int id) => Find(id)?.Member.Name ?? string.Empty;

    /// <summary>Saves the list: a member with id 0 is new, any other is updated when something changed.</summary>
    public void ReplaceMembers(IReadOnlyList<StaffMember> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        using var context = database.Open();
        var now = DateTime.UtcNow;
        var stored = context.Users.ToDictionary(user => user.UserId);
        foreach (var member in members)
        {
            if (member.Id == 0 || !stored.TryGetValue(member.Id, out var user))
            {
                context.Users.Add(Apply(new User { CreatedAt = now }, member, now));
                continue;
            }

            if (ToMember(user) != member)
            {
                Apply(user, member, now);
            }
        }

        context.SaveChanges();
    }

    public int Add(StaffMember member, string passwordHash)
    {
        using var context = database.Open();
        var now = DateTime.UtcNow;
        var user = Apply(new User { CreatedAt = now }, member, now);
        user.PasswordHash = passwordHash.Length == 0 ? null : passwordHash;
        context.Users.Add(user);
        context.SaveChanges();
        return user.UserId;
    }

    public void SetPasswordHash(int id, string hash) => Update(id, user => user.PasswordHash = hash.Length == 0 ? null : hash);

    public void SetPhoto(int id, string? path) => Update(id, user => user.PhotoPath = path);

    private void Update(int id, Action<User> change)
    {
        using var context = database.Open();
        if (context.Users.Find(id) is { } user)
        {
            change(user);
            user.UpdatedAt = DateTime.UtcNow;
            context.SaveChanges();
        }
    }

    private static User Apply(User user, StaffMember member, DateTime now)
    {
        user.FullName = member.Name;
        user.Email = member.Email.Length == 0 ? null : member.Email;
        user.UserCode = member.Code;
        user.Role = member.Role.ToString();
        user.IsActive = member.Status == AccountStatus.Active;
        user.UpdatedAt = now;
        return user;
    }

    private static StaffMember ToMember(User user) => new(
        user.UserId,
        user.FullName,
        user.Email ?? string.Empty,
        user.UserCode,
        Enum.Parse<UserRole>(user.Role),
        user.IsActive ? AccountStatus.Active : AccountStatus.Inactive);

    private static StaffRecord ToRecord(User user) => new(ToMember(user), user.PasswordHash ?? string.Empty, user.PhotoPath);
}
