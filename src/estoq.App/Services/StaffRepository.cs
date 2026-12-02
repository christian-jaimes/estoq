using System.Globalization;
using Estoq.Core.Roles;
using Estoq.Core.Settings;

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

    StaffRecord? Find(Guid id);

    StaffRecord? FindByCode(string code);

    StaffRecord? FindByEmail(string email);

    /// <summary>The person's full name, or an empty string when nobody has this id (rows older than the staff table).</summary>
    string NameOf(Guid id);

    /// <summary>The person's full name from the id text stored in another table; empty when it is blank or unknown.</summary>
    string NameOf(string id);

    /// <summary>True once an owner exists; decides between the setup wizard and sign-in.</summary>
    bool HasOwner { get; }

    /// <summary>Saves the staff list as the directory left it. Passwords and photos of people already stored are kept.</summary>
    void ReplaceMembers(IReadOnlyList<StaffMember> members);

    /// <summary>Adds a person, with the password hash when they sign in with an email.</summary>
    void Add(StaffMember member, string passwordHash);

    void SetPasswordHash(Guid id, string hash);

    void SetPhoto(Guid id, string? path);
}

public sealed class CsvStaffRepository : IStaffRepository
{
    public const string FileName = "dummy_staff.csv";

    private const string Header = "staff_id,full_name,email,user_code,password_hash,role,status,photo_path,created_at,updated_at";

    public bool HasOwner => All().Any(record => record.Member.Role == UserRole.Owner);

    public IReadOnlyList<StaffRecord> All() => Load().Select(entry => entry.Record).ToList();

    public IReadOnlyList<StaffMember> Members() => All().Select(record => record.Member).ToList();

    public StaffRecord? Find(Guid id) => All().FirstOrDefault(record => record.Member.Id == id);

    public StaffRecord? FindByCode(string code) => All().FirstOrDefault(record => record.Member.Code == code);

    public StaffRecord? FindByEmail(string email) => All().FirstOrDefault(record =>
        record.Member.Email.Length > 0 && string.Equals(record.Member.Email, email, StringComparison.OrdinalIgnoreCase));

    public string NameOf(Guid id) => Find(id)?.Member.Name ?? string.Empty;

    public string NameOf(string id) => Guid.TryParse(id, out var guid) ? NameOf(guid) : string.Empty;

    public void ReplaceMembers(IReadOnlyList<StaffMember> members)
    {
        var stored = Load().ToDictionary(entry => entry.Record.Member.Id);
        var now = DateTime.Now;
        Save(members.Select(member =>
        {
            stored.TryGetValue(member.Id, out var old);
            var created = old?.CreatedAt ?? now;
            var changed = old is null || old.Record.Member != member;
            return new Entry(new StaffRecord(member, old?.Record.PasswordHash ?? string.Empty, old?.Record.PhotoPath), created, changed ? now : old!.UpdatedAt);
        }));
    }

    public void Add(StaffMember member, string passwordHash)
    {
        var now = DateTime.Now;
        Save(Load().Append(new Entry(new StaffRecord(member, passwordHash, null), now, now)));
    }

    public void SetPasswordHash(Guid id, string hash) => Update(id, record => record with { PasswordHash = hash });

    public void SetPhoto(Guid id, string? path) => Update(id, record => record with { PhotoPath = path });

    private static void Update(Guid id, Func<StaffRecord, StaffRecord> change)
    {
        var now = DateTime.Now;
        Save(Load().Select(entry => entry.Record.Member.Id == id ? entry with { Record = change(entry.Record), UpdatedAt = now } : entry));
    }

    private static List<Entry> Load()
    {
        var result = new List<Entry>();
        foreach (var row in CsvFile.Read(FileName))
        {
            if (!Guid.TryParse(CsvFile.Get(row, "staff_id"), out var id)
                || !Enum.TryParse<UserRole>(CsvFile.Get(row, "role"), true, out var role)
                || !Enum.TryParse<AccountStatus>(CsvFile.Get(row, "status"), true, out var status))
            {
                continue;
            }

            var photo = CsvFile.Get(row, "photo_path");
            var member = new StaffMember(id, CsvFile.Get(row, "full_name"), CsvFile.Get(row, "email"), CsvFile.Get(row, "user_code"), role, status);
            result.Add(new Entry(
                new StaffRecord(member, CsvFile.Get(row, "password_hash"), photo.Length == 0 ? null : photo),
                CsvFile.TryParseStamp(CsvFile.Get(row, "created_at"), out var created) ? created : DateTime.Now,
                CsvFile.TryParseStamp(CsvFile.Get(row, "updated_at"), out var updated) ? updated : DateTime.Now));
        }

        return result;
    }

    private static void Save(IEnumerable<Entry> entries) => CsvFile.Write(FileName, Header, entries.Select(entry => CsvFile.Line(
        entry.Record.Member.Id.ToString("D", CultureInfo.InvariantCulture),
        entry.Record.Member.Name,
        entry.Record.Member.Email,
        entry.Record.Member.Code,
        entry.Record.PasswordHash,
        entry.Record.Member.Role.ToString(),
        entry.Record.Member.Status.ToString(),
        entry.Record.PhotoPath ?? string.Empty,
        CsvFile.Stamp(entry.CreatedAt),
        CsvFile.Stamp(entry.UpdatedAt))));

    private sealed record Entry(StaffRecord Record, DateTime CreatedAt, DateTime UpdatedAt);
}
