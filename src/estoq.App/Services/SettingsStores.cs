using System.Globalization;
using Estoq.Core.Settings;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>
/// The store's own settings as one key and value per row (<c>dummy_store_settings.csv</c>): name, address, currencies, tax, low-stock
/// threshold, inactivity timeout, return window, receipt printer, default location. A key that is missing reads as the caller's fallback.
/// </summary>
public interface IStoreSettingsTable
{
    string Value(string key, string fallback = "");

    /// <summary>Saves the values in one write, stamping each with the time and the person who changed it.</summary>
    void Save(IReadOnlyDictionary<string, string> values, Guid staffId);

    void Save(string key, string value, Guid staffId) => Save(new Dictionary<string, string> { [key] = value }, staffId);

    /// <summary>True once the setup wizard (or a hand-made file) has stored a store name.</summary>
    bool HasStore { get; }
}

public sealed class CsvStoreSettingsTable : IStoreSettingsTable
{
    public const string FileName = "dummy_store_settings.csv";

    private const string Header = "setting_key,setting_value,updated_at,staff_id";

    public bool HasStore => Value(StoreKeys.Name).Length > 0;

    public string Value(string key, string fallback = "")
    {
        foreach (var row in CsvFile.Read(FileName))
        {
            if (string.Equals(CsvFile.Get(row, "setting_key"), key, StringComparison.OrdinalIgnoreCase))
            {
                var value = CsvFile.Get(row, "setting_value");
                return value.Length > 0 ? value : fallback;
            }
        }

        return fallback;
    }

    public void Save(IReadOnlyDictionary<string, string> values, Guid staffId)
    {
        var rows = CsvFile.Read(FileName)
            .Select(row => (Key: CsvFile.Get(row, "setting_key"), Value: CsvFile.Get(row, "setting_value"), At: CsvFile.Get(row, "updated_at"), Who: CsvFile.Get(row, "staff_id")))
            .ToList();
        var now = CsvFile.Stamp(DateTime.Now);
        var who = staffId == Guid.Empty ? string.Empty : staffId.ToString("D", CultureInfo.InvariantCulture);
        foreach (var (key, value) in values)
        {
            var index = rows.FindIndex(row => string.Equals(row.Key, key, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                rows[index] = (rows[index].Key, value, now, who);
            }
            else
            {
                rows.Add((key, value, now, who));
            }
        }

        CsvFile.Write(FileName, Header, rows.Select(row => CsvFile.Line(row.Key, row.Value, row.At, row.Who)));
    }
}

/// <summary>The keys of <c>dummy_store_settings.csv</c>.</summary>
public static class StoreKeys
{
    public const string Name = "store_name";
    public const string TaxId = "tax_id";
    public const string Address = "address";
    public const string City = "city";
    public const string PostalCode = "postal_code";
    public const string CountryCode = "country_code";
    public const string Phone = "phone";
    public const string Email = "email";
    public const string LogoPath = "logo_path";
    public const string BaseCurrency = "base_currency";
    public const string AcceptedCurrencies = "accepted_currencies";
    public const string TaxPercent = "tax_percent";
    public const string TaxMode = "tax_mode";
    public const string StoreLanguage = "store_language";
    public const string LowStockThreshold = "low_stock_threshold";
    public const string InactivityMinutes = "inactivity_timeout_minutes";
    public const string ReturnWindowDays = "return_window_days";
    public const string ReceiptPrinter = "receipt_printer";
    public const string ReceiptPaperMillimetres = "receipt_paper_mm";
    public const string DefaultLocation = "default_location_code";
}

/// <summary>The append-only trail of settings and staff changes (<c>dummy_audit_log.csv</c>): what changed, from what to what, who and when. It is kept but not shown in the app.</summary>
public interface IAuditLog
{
    void Append(IEnumerable<SettingChange> changes);

    IReadOnlyList<SettingChange> Read(SettingsSection section);
}

public sealed class CsvAuditLog : IAuditLog
{
    public const string FileName = "dummy_audit_log.csv";

    public void Append(IEnumerable<SettingChange> changes)
    {
        var lines = changes.Select(change => CsvFile.Line(
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..12],
            change.Section.ToString(),
            change.Field,
            change.OldValue ?? string.Empty,
            change.NewValue ?? string.Empty,
            change.User,
            CsvFile.Stamp(change.At))).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        if (!CsvFile.Exists(FileName))
        {
            CsvFile.Write(FileName, "audit_log_id,section,field_name,old_value,new_value,staff_name,created_at", []);
        }

        CsvFile.Append(FileName, lines);
    }

    public IReadOnlyList<SettingChange> Read(SettingsSection section) => CsvFile.Read(FileName)
        .Where(row => string.Equals(CsvFile.Get(row, "section"), section.ToString(), StringComparison.OrdinalIgnoreCase))
        .Select(row => new SettingChange(
            section,
            CsvFile.Get(row, "field_name"),
            CsvFile.Get(row, "old_value"),
            CsvFile.Get(row, "new_value"),
            CsvFile.Get(row, "staff_name"),
            CsvFile.TryParseStamp(CsvFile.Get(row, "created_at"), out var at) ? new DateTimeOffset(at) : DateTimeOffset.MinValue))
        .ToList();
}

/// <summary>Every exchange rate ever recorded (<c>dummy_exchange_rates.csv</c>). Append-only: a new rate is a new row, never an overwrite.</summary>
public interface IExchangeRateStore
{
    /// <summary>The book of every recorded rate, in the order they were recorded.</summary>
    ExchangeRateBook Load(string baseCurrency);

    void Append(string currency, decimal rate, DateTimeOffset effectiveAt, Guid staffId);
}

public sealed class CsvExchangeRateStore : IExchangeRateStore
{
    public const string FileName = "dummy_exchange_rates.csv";

    private readonly IStaffRepository _staff;

    public CsvExchangeRateStore(IStaffRepository staff) => _staff = staff;

    public ExchangeRateBook Load(string baseCurrency)
    {
        var book = new ExchangeRateBook(baseCurrency);
        foreach (var row in CsvFile.Read(FileName))
        {
            if (CsvFile.TryParseStamp(CsvFile.Get(row, "effective_at"), out var effective))
            {
                var recorded = CsvFile.TryParseStamp(CsvFile.Get(row, "created_at"), out var created) ? created : effective;
                book.Append(CsvFile.Get(row, "currency"), CsvFile.Decimal(CsvFile.Get(row, "rate_to_base")), new DateTimeOffset(effective),
                    _staff.NameOf(CsvFile.Get(row, "staff_id")), new DateTimeOffset(recorded));
            }
        }

        return book;
    }

    public void Append(string currency, decimal rate, DateTimeOffset effectiveAt, Guid staffId)
    {
        if (!CsvFile.Exists(FileName))
        {
            CsvFile.Write(FileName, "rate_id,currency,rate_to_base,effective_at,staff_id,created_at", []);
        }

        var next = CsvFile.Read(FileName)
            .Select(row => CsvFile.Get(row, "rate_id"))
            .Where(id => id.StartsWith("RATE-", StringComparison.OrdinalIgnoreCase))
            .Select(id => int.TryParse(id.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max() + 1;
        CsvFile.Append(FileName,
        [
            CsvFile.Line(
                $"RATE-{next:D4}",
                currency.ToUpperInvariant(),
                CsvFile.Number(rate),
                CsvFile.Stamp(effectiveAt),
                staffId == Guid.Empty ? string.Empty : staffId.ToString("D", CultureInfo.InvariantCulture),
                CsvFile.Stamp(DateTimeOffset.Now)),
        ]);
    }
}

/// <summary>
/// What each person chose for how the app looks and reads: language, theme, date and time format, first day of the week and the glass look.
/// One row per person (<c>dummy_user_preferences.csv</c>, keyed by staff id), so people sharing a laptop each keep their own.
/// </summary>
public sealed record UserPreferences(DisplayPreferences Display, AppLanguage? Language, ThemePreference Theme)
{
    /// <summary>What a person gets before saving anything: the default formats, the store language and the system theme.</summary>
    public static UserPreferences Default { get; } = new(DisplayPreferences.Default, null, ThemePreference.System);
}

public interface IUserPreferenceStore
{
    /// <summary>The person's saved preferences, or <see cref="UserPreferences.Default"/> when they have none (or <paramref name="staffId"/> is empty).</summary>
    UserPreferences Load(Guid staffId);

    void Save(Guid staffId, UserPreferences preferences);
}

public sealed class CsvUserPreferenceStore : IUserPreferenceStore
{
    public const string FileName = "dummy_user_preferences.csv";

    private const string Header = "staff_id,language,theme,date_format,time_format,first_day_of_week,glass_frost_percent,glass_transparency_percent,updated_at";

    public UserPreferences Load(Guid staffId)
    {
        if (staffId == Guid.Empty)
        {
            return UserPreferences.Default;
        }

        var key = staffId.ToString("D", CultureInfo.InvariantCulture);
        var row = CsvFile.Read(FileName).FirstOrDefault(r => string.Equals(CsvFile.Get(r, "staff_id"), key, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return UserPreferences.Default;
        }

        var fallback = DisplayPreferences.Default;
        var display = new DisplayPreferences(
            Enum.GetValues<DateFormatChoice>().FirstOrDefault(c => DisplayPreferences.PatternOf(c) == CsvFile.Get(row, "date_format"), fallback.DateFormat),
            Enum.GetValues<TimeFormatChoice>().FirstOrDefault(c => DisplayPreferences.PatternOf(c) == CsvFile.Get(row, "time_format"), fallback.TimeFormat),
            Enum.TryParse<WeekStart>(CsvFile.Get(row, "first_day_of_week"), true, out var week) ? week : fallback.FirstDayOfWeek,
            Percent(row, "glass_frost_percent", fallback.GlassFrostPercent),
            Percent(row, "glass_transparency_percent", fallback.GlassTransparencyPercent));
        AppLanguage? language = CsvFile.Get(row, "language").ToLowerInvariant() switch
        {
            "en" => AppLanguage.English,
            "es" => AppLanguage.Spanish,
            _ => null,
        };
        return new UserPreferences(display, language, Enum.TryParse<ThemePreference>(CsvFile.Get(row, "theme"), true, out var theme) ? theme : ThemePreference.System);
    }

    public void Save(Guid staffId, UserPreferences preferences)
    {
        if (staffId == Guid.Empty)
        {
            return;
        }

        var key = staffId.ToString("D", CultureInfo.InvariantCulture);
        var kept = CsvFile.Read(FileName)
            .Where(row => !string.Equals(CsvFile.Get(row, "staff_id"), key, StringComparison.OrdinalIgnoreCase))
            .Select(row => CsvFile.Line(
                CsvFile.Get(row, "staff_id"), CsvFile.Get(row, "language"), CsvFile.Get(row, "theme"), CsvFile.Get(row, "date_format"),
                CsvFile.Get(row, "time_format"), CsvFile.Get(row, "first_day_of_week"), CsvFile.Get(row, "glass_frost_percent"),
                CsvFile.Get(row, "glass_transparency_percent"), CsvFile.Get(row, "updated_at")))
            .ToList();
        kept.Add(CsvFile.Line(
            key,
            preferences.Language switch { AppLanguage.English => "en", AppLanguage.Spanish => "es", _ => string.Empty },
            preferences.Theme.ToString(),
            DisplayPreferences.PatternOf(preferences.Display.DateFormat),
            DisplayPreferences.PatternOf(preferences.Display.TimeFormat),
            preferences.Display.FirstDayOfWeek.ToString(),
            preferences.Display.GlassFrostPercent.ToString(CultureInfo.InvariantCulture),
            preferences.Display.GlassTransparencyPercent.ToString(CultureInfo.InvariantCulture),
            CsvFile.Stamp(DateTime.Now)));
        CsvFile.Write(FileName, Header, kept);
    }

    private static int Percent(IReadOnlyDictionary<string, string> row, string column, int fallback) =>
        int.TryParse(CsvFile.Get(row, column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? Math.Clamp(value, 0, 100) : fallback;
}
