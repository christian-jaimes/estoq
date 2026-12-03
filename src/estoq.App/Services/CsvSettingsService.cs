using System.Globalization;
using Estoq.Core.Receipts;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Core.Settings;
using Estoq.Core.Setup;
using Estoq.Core.SignIn;

namespace Estoq.App.Services;

/// <summary>
/// Settings on the dummy data files, with the Core rules applied and every change audited. The store profile and store-wide values are rows of
/// <c>dummy_store_settings.csv</c>, staff and passwords are <c>dummy_staff.csv</c> (the table sign-in checks), rates are <c>dummy_exchange_rates.csv</c>
/// (append-only), discounts are <c>dummy_discount.csv</c>, each person's preferences are a row of <c>dummy_user_preferences.csv</c> and the audit trail is
/// <c>dummy_audit_log.csv</c>. Everything is read fresh and saved at once, so changes survive a restart.
/// </summary>
public sealed class CsvSettingsService : ISettingsService, IStockSettings
{
    private const string DiscountFile = "dummy_discount.csv";
    private const string DiscountHeader = "discount,update_at,is_active,cashier_enabled,manager_enabled,owner_enabled";
    private const string DiscountDateFormat = "dd-MM-yy";

    private readonly ISessionService _session;
    private readonly IStaffRepository _staff;
    private readonly IStoreSettingsTable _table;
    private readonly IExchangeRateStore _rates;
    private readonly IAuditLog _audit;
    private readonly IUserPreferenceStore _preferences;
    private readonly IDisplayFormat _display;

    public CsvSettingsService(
        ISessionService session,
        IStaffRepository staff,
        IStoreSettingsTable table,
        IExchangeRateStore rates,
        IAuditLog audit,
        IUserPreferenceStore preferences,
        IDisplayFormat display)
    {
        _session = session;
        _staff = staff;
        _table = table;
        _rates = rates;
        _audit = audit;
        _preferences = preferences;
        _display = display;
    }

    public event EventHandler? Changed;

    public TimeSpan InactivityTimeout => InactivityPolicy.Clamp(TimeSpan.FromMinutes(
        double.TryParse(_table.Value(StoreKeys.InactivityMinutes), NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes) ? minutes : InactivityPolicy.DefaultTimeout.TotalMinutes));

    public int LowStockThreshold => int.TryParse(_table.Value(StoreKeys.LowStockThreshold), NumberStyles.None, CultureInfo.InvariantCulture, out var threshold) && LowStockPolicy.IsValid(threshold)
        ? threshold
        : LowStockPolicy.DefaultThreshold;

    public IReadOnlyList<StaffMember> Staff => _staff.Members();

    private string ActorName => _session.UserName ?? string.Empty;

    private UserRole ActorRole => _session.Role;

    private Guid ActorId => _session.CurrentUser?.StaffId ?? Guid.Empty;

    public AccountProfile GetAccount()
    {
        var record = _staff.Find(ActorId);
        var current = _session.CurrentUser;
        return new AccountProfile(
            record?.Member.Name ?? current?.Name ?? string.Empty,
            record?.Member.Email ?? string.Empty,
            record?.Member.Code ?? string.Empty,
            ActorRole,
            record?.PhotoPath);
    }

    public ValidationCode SaveAccount(AccountProfile profile)
    {
        var current = GetAccount();
        var problem = AccountRules.ValidateName(profile.Name);
        if (problem == ValidationCode.None)
        {
            problem = AccountRules.ValidateEmail(current.Role, profile.Email);
        }

        if (problem != ValidationCode.None)
        {
            return problem;
        }

        if (_staff.Find(ActorId) is { } record)
        {
            var updated = current with { Name = profile.Name.Trim(), Email = profile.Email.Trim(), PhotoPath = profile.PhotoPath };
            _staff.ReplaceMembers([.. _staff.Members().Select(member => member.Id == record.Member.Id ? member with { Name = updated.Name, Email = updated.Email } : member)]);
            _staff.SetPhoto(record.Member.Id, updated.PhotoPath);
            Record(SettingsDiff.Compare(SettingsSection.Account, Fields(current), Fields(updated), ActorName, DateTimeOffset.Now));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return ValidationCode.None;
    }

    public ValidationCode ChangePassword(string password, string confirmation)
    {
        var problem = SetupRules.ValidatePassword(password);
        if (problem == ValidationCode.None)
        {
            problem = SetupRules.ValidatePasswordConfirmation(password, confirmation);
        }

        if (problem != ValidationCode.None)
        {
            return problem;
        }

        if (_staff.Find(ActorId) is not null)
        {
            _staff.SetPasswordHash(ActorId, PasswordHasher.Hash(password));
        }

        // The entry shows that a change happened, never the value.
        Record([new SettingChange(SettingsSection.Account, "Password", null, "••••••••", ActorName, DateTimeOffset.Now)]);
        Changed?.Invoke(this, EventArgs.Empty);
        return ValidationCode.None;
    }

    public DisplayPreferences GetPreferences() => _preferences.Load(ActorId).Display;

    public void SavePreferences(DisplayPreferences preferences)
    {
        var saved = _preferences.Load(ActorId);
        var changes = SettingsDiff.Compare(SettingsSection.Preferences, saved.Display.ToFields(), preferences.ToFields(), ActorName, DateTimeOffset.Now);
        if (changes.Count == 0)
        {
            return;
        }

        _preferences.Save(ActorId, saved with { Display = preferences });
        _display.Set(preferences);
        Record(changes);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public StoreProfile GetStore() => StoreProfileMapper.Read(_table);

    public ValidationCode SaveStore(StoreProfile profile)
    {
        if (!RolePermissions.IsAllowed(ActorRole, Permission.SettingsStore))
        {
            return ValidationCode.Required;
        }

        var problem = StoreRules.Validate(profile);
        if (problem != ValidationCode.None)
        {
            return problem;
        }

        var normalized = profile with
        {
            Name = profile.Name.Trim(),
            AcceptedCurrencies = Currencies.NormalizeAccepted(profile.BaseCurrency, profile.AcceptedCurrencies),
        };
        var before = GetStore();
        Record(SettingsDiff.Compare(SettingsSection.Store, before.ToFields(), normalized.ToFields(), ActorName, DateTimeOffset.Now));
        _table.Save(StoreProfileMapper.ToValues(normalized), ActorId);
        Changed?.Invoke(this, EventArgs.Empty);
        return ValidationCode.None;
    }

    public ReceiptPrinterSettings GetReceiptPrinter() => StoreProfileMapper.ReadPrinter(_table);

    public bool SaveReceiptPrinter(ReceiptPrinterSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!RolePermissions.IsAllowed(ActorRole, Permission.SettingsStore))
        {
            return false;
        }

        var changes = SettingsDiff.Compare(SettingsSection.Store, GetReceiptPrinter().ToFields(), settings.ToFields(), ActorName, DateTimeOffset.Now).ToList();
        if (changes.Count > 0)
        {
            Record(changes);
            _table.Save(StoreProfileMapper.ToValues(settings), ActorId);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    public bool SaveInactivityTimeout(TimeSpan timeout)
    {
        if (ActorRole != UserRole.Owner || !InactivityPolicy.IsValidTimeout(timeout))
        {
            return false;
        }

        var before = InactivityTimeout;
        if (before != timeout)
        {
            _table.Save(StoreKeys.InactivityMinutes, timeout.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture), ActorId);
            Record([new SettingChange(SettingsSection.Store, "InactivityTimeout",
                before.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture),
                timeout.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture), ActorName, DateTimeOffset.Now)]);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    public bool SaveLowStockThreshold(int threshold)
    {
        if (ActorRole is UserRole.Cashier || !LowStockPolicy.IsValid(threshold))
        {
            return false;
        }

        var before = LowStockThreshold;
        if (before != threshold)
        {
            _table.Save(StoreKeys.LowStockThreshold, threshold.ToString(CultureInfo.InvariantCulture), ActorId);
            Record([new SettingChange(SettingsSection.Store, LowStockPolicy.SettingKey,
                before.ToString(CultureInfo.InvariantCulture),
                threshold.ToString(CultureInfo.InvariantCulture), ActorName, DateTimeOffset.Now)]);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    public DiscountSettings GetDiscounts()
    {
        var options = CsvFile.Read(DiscountFile)
            .Select(row => new DiscountOption(
                CsvFile.Decimal(CsvFile.Get(row, "discount")),
                CsvFile.Flag(CsvFile.Get(row, "is_active")),
                CsvFile.Flag(CsvFile.Get(row, "cashier_enabled")),
                CsvFile.Flag(CsvFile.Get(row, "manager_enabled")),
                CsvFile.Flag(CsvFile.Get(row, "owner_enabled"))))
            .Where(option => DiscountSettings.IsValidOption(option.Percent))
            .OrderBy(option => option.Percent)
            .ToList();
        return new DiscountSettings(options);
    }

    public bool SaveDiscounts(DiscountSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!SettingsSections.CanOpen(ActorRole, SettingsSection.Discounts))
        {
            return false;
        }

        var saved = GetDiscounts();
        var before = saved.ToFields();
        var after = settings.ToFields();
        var now = DateTimeOffset.Now;
        var changes = SettingsDiff.Compare(SettingsSection.Discounts, before, after, ActorName, now).ToList();

        // A removed percentage has no entry in the new list, so it is recorded here.
        changes.AddRange(before.Where(pair => !after.ContainsKey(pair.Key))
            .Select(pair => new SettingChange(SettingsSection.Discounts, pair.Key, pair.Value, "Removed", ActorName, now)));
        if (changes.Count > 0)
        {
            // Each row keeps the date it was last changed; unchanged rows keep the old one.
            var dates = CsvFile.Read(DiscountFile).ToDictionary(row => CsvFile.Decimal(CsvFile.Get(row, "discount")), row => CsvFile.Get(row, "update_at"));
            var today = DateTime.Now.ToString(DiscountDateFormat, CultureInfo.InvariantCulture);
            CsvFile.Write(DiscountFile, DiscountHeader, settings.Options.OrderBy(option => option.Percent).Select(option =>
            {
                var unchanged = saved.Options.Any(old => old == option);
                return CsvFile.Line(
                    CsvFile.Number(option.Percent),
                    unchanged && dates.TryGetValue(option.Percent, out var date) && date.Length > 0 ? date : today,
                    Flag(option.IsActive), Flag(option.Cashier), Flag(option.Manager), Flag(option.Owner));
            }));
            Record(changes);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    public StaffError AddStaff(string name, string? email, UserRole role, out StaffMember? added)
    {
        var directory = StaffList();
        var error = directory.Add(ActorRole, ActorName, DateTimeOffset.Now, name, email, role, out added, out var audit);
        Applied(error, directory, audit);
        return error;
    }

    public StaffError EditStaff(Guid id, string name, string? email, UserRole role)
    {
        var directory = StaffList();
        var error = directory.Edit(ActorRole, ActorName, DateTimeOffset.Now, id, name, email, role, out var audit);
        Applied(error, directory, audit);
        return error;
    }

    public StaffError SetStaffStatus(Guid id, AccountStatus status)
    {
        var directory = StaffList();
        var error = directory.SetStatus(ActorRole, ActorName, DateTimeOffset.Now, id, status, out var audit);
        Applied(error, directory, audit);
        return error;
    }

    public StaffError RegenerateStaffCode(Guid id)
    {
        var directory = StaffList();
        var error = directory.RegenerateCode(ActorRole, ActorName, DateTimeOffset.Now, id, out var audit);
        Applied(error, directory, audit);
        return error;
    }

    public IReadOnlyList<CurrentRate> CurrentRates()
    {
        var store = GetStore();
        var book = _rates.Load(store.BaseCurrency);
        var now = DateTimeOffset.Now;
        var rows = new List<CurrentRate> { new(store.BaseCurrency, true, null) };
        rows.AddRange(store.AcceptedCurrencies.Select(code => new CurrentRate(code, false, book.RateAt(code, now))));
        return rows;
    }

    public bool AddAcceptedCurrency(string code)
    {
        var store = GetStore();
        return CurrencyCatalog.Find(code) is { } item && ChangeAccepted(store, store.AcceptedCurrencies.Append(item.Code));
    }

    public bool RemoveAcceptedCurrency(string code)
    {
        var store = GetStore();
        return ChangeAccepted(store, store.AcceptedCurrencies.Where(c => !string.Equals(c, code, StringComparison.OrdinalIgnoreCase)));
    }

    private bool ChangeAccepted(StoreProfile store, IEnumerable<string> codes)
    {
        if (!RolePermissions.IsAllowed(ActorRole, Permission.SettingsStore))
        {
            return false;
        }

        var updated = store with { AcceptedCurrencies = Currencies.NormalizeAccepted(store.BaseCurrency, codes) };
        if (StoreRules.Validate(updated) != ValidationCode.None)
        {
            return false;
        }

        var changes = SettingsDiff.Compare(SettingsSection.Store, store.ToFields(), updated.ToFields(), ActorName, DateTimeOffset.Now);
        if (changes.Count > 0)
        {
            Record(changes);
            _table.Save(StoreKeys.AcceptedCurrencies, string.Join('|', updated.AcceptedCurrencies), ActorId);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    public IReadOnlyList<RateEntry> RateHistory(string currency) => _rates.Load(GetStore().BaseCurrency).History(currency);

    public bool UpdateRate(string currency, decimal rate, DateTimeOffset effectiveAt)
    {
        var store = GetStore();
        if (!ExchangeRateBook.CanUpdate(ActorRole) || !store.AcceptedCurrencies.Contains(currency, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        // The book applies the rules (positive, within range, never the base currency); only a rate it accepts is stored.
        if (!_rates.Load(store.BaseCurrency).Append(currency, rate, effectiveAt, ActorName, DateTimeOffset.Now))
        {
            return false;
        }

        _rates.Append(currency, rate, effectiveAt, ActorId);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public IReadOnlyList<SettingChange> History(SettingsSection section) =>
        SettingsSections.CanSeeHistory(ActorRole)
            ? _audit.Read(section).OrderByDescending(change => change.At).ToList()
            : [];

    private static string Flag(bool value) => value ? "TRUE" : "FALSE";

    private static Dictionary<string, string> Fields(AccountProfile profile) => new()
    {
        ["Name"] = profile.Name,
        ["Email"] = profile.Email,
        ["Photo"] = profile.PhotoPath ?? string.Empty,
    };

    private StaffDirectory StaffList() => new(_staff.Members());

    private void Applied(StaffError error, StaffDirectory directory, IReadOnlyList<SettingChange> audit)
    {
        if (error != StaffError.None)
        {
            return;
        }

        _staff.ReplaceMembers(directory.Members);
        Record(audit);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Record(IEnumerable<SettingChange> changes) => _audit.Append(changes);
}
