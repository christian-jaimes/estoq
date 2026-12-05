using Estoq.Core.Backup;
using Estoq.Core.Settings;
using Estoq.Core.Setup;
using Estoq.Infrastructure.Backup;

namespace Estoq.App.Services;

/// <summary>
/// First-run setup on the dummy data files: validates with the Core rules, adds the owner to the staff table and writes the store profile to the
/// store settings table, so the wizard is skipped on the next launch (to see it again, empty <c>dummy_staff.csv</c> down to its header line).
/// </summary>
public sealed class SetupService : ISetupService
{
    private readonly IAccountService _accounts;
    private readonly IStaffRepository _staff;
    private readonly IStoreSettingsTable _table;
    private readonly IBackupKeyStore _backupKeys;
    private readonly BackupStateStore _backupState;

    public SetupService(IAccountService accounts, IStaffRepository staff, IStoreSettingsTable table, IBackupKeyStore backupKeys, BackupStateStore backupState)
    {
        _accounts = accounts;
        _staff = staff;
        _table = table;
        _backupKeys = backupKeys;
        _backupState = backupState;
    }

    public bool IsSetupComplete => _staff.HasOwner && _table.HasStore;

    public int OwnerId { get; private set; }

    public string GenerateUserCode() => UserCode.Generate();

    /// <summary>
    /// A new recovery key. It is real: the backup key is derived from it and kept on this computer (DPAPI), so every backup from now on opens with this
    /// key, also on a new computer. The key itself is never stored. Backups start with the first run of the schedule.
    /// </summary>
    public string GenerateRecoveryKey()
    {
        var key = RecoveryKey.Generate();
        _backupKeys.Establish(key);
        _backupState.Update(s => s.EnabledUtc = DateTime.UtcNow);
        return key;
    }

    public Task<ValidationCode> CompleteAsync(SetupRequest request, string ownerPassword)
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidationCode[] checks =
        [
            SetupRules.ValidateRequired(request.OwnerName),
            SetupRules.ValidateOwnerEmail(request.OwnerEmail),
            SetupRules.ValidatePassword(ownerPassword),
            SetupRules.ValidateRequired(request.StoreName),
            Currencies.IsValidCode(request.BaseCurrency) ? ValidationCode.None : ValidationCode.InvalidCurrency,
            SetupRules.ValidateOptionalEmail(request.StoreEmail),
            UserCode.IsValid(request.UserCode) ? ValidationCode.None : ValidationCode.Required,
        ];

        var error = checks.FirstOrDefault(code => code != ValidationCode.None);
        if (error == ValidationCode.None)
        {
            OwnerId = _accounts.RegisterOwner(request.OwnerName, request.UserCode, request.OwnerEmail, ownerPassword);
            var profile = new StoreProfile(
                request.StoreName.Trim(), request.TaxId.Trim(), request.Address.Trim(), request.City.Trim(), request.PostalCode.Trim(), request.CountryCode,
                request.Phone.Trim(), request.StoreEmail.Trim(), request.BaseCurrency, Currencies.NormalizeAccepted(request.BaseCurrency, request.AcceptedCurrencies),
                request.TaxRate, request.TaxMode, request.StoreLanguage, request.LogoPath);
            _table.Save(StoreProfileMapper.ToValues(profile), OwnerId);
        }

        return Task.FromResult(error);
    }
}
