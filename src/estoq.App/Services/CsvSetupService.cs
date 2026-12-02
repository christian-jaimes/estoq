using System.Security.Cryptography;
using System.Text;
using Estoq.Core.Settings;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>
/// First-run setup on the dummy data files: validates with the Core rules, adds the owner to the staff table and writes the store profile to the
/// store settings table, so the wizard is skipped on the next launch (to see it again, empty <c>dummy_staff.csv</c> down to its header line).
/// The recovery key format is a placeholder until the encryption spike decides the real one (docs/technical/encryption.md).
/// </summary>
public sealed class CsvSetupService : ISetupService
{
    private readonly IAccountService _accounts;
    private readonly IStaffRepository _staff;
    private readonly IStoreSettingsTable _table;

    public CsvSetupService(IAccountService accounts, IStaffRepository staff, IStoreSettingsTable table)
    {
        _accounts = accounts;
        _staff = staff;
        _table = table;
    }

    // No 0, 1, I, O: easy to read from paper.
    private const string KeyAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int KeyGroups = 6;
    private const int KeyGroupLength = 4;

    public bool IsSetupComplete => _staff.HasOwner && _table.HasStore;

    public Guid OwnerId { get; private set; }

    public string GenerateUserCode() => UserCode.Generate();

    public string GenerateRecoveryKey()
    {
        var key = new StringBuilder();
        for (var group = 0; group < KeyGroups; group++)
        {
            if (group > 0)
            {
                key.Append('-');
            }

            for (var i = 0; i < KeyGroupLength; i++)
            {
                key.Append(KeyAlphabet[RandomNumberGenerator.GetInt32(KeyAlphabet.Length)]);
            }
        }

        return key.ToString();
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
