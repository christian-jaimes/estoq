using System.Globalization;
using Estoq.Core.Settings;
using Estoq.Core.Setup;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>The store-wide key/value settings (the <c>store_settings</c> table). Reads are cached until the next save.</summary>
public interface IStoreSettingsTable
{
    string Value(string key, string fallback = "");

    void Save(IReadOnlyDictionary<string, string> values, int staffId);

    void Save(string key, string value, int staffId) => Save(new Dictionary<string, string> { [key] = value }, staffId);

    /// <summary>True once the store has a name, which the setup wizard sets.</summary>
    bool HasStore { get; }
}

public sealed class DbStoreSettingsTable(IAppDatabase database) : IStoreSettingsTable
{
    private readonly object _gate = new();
    private Dictionary<string, string>? _cache;

    public bool HasStore => Value(StoreKeys.Name).Length > 0;

    public string Value(string key, string fallback = "")
    {
        lock (_gate)
        {
            _cache ??= Load();
            return _cache.TryGetValue(key, out var value) && value.Length > 0 ? value : fallback;
        }
    }

    public void Save(IReadOnlyDictionary<string, string> values, int staffId)
    {
        ArgumentNullException.ThrowIfNull(values);
        lock (_gate)
        {
            using var context = database.Open();
            var now = DateTime.UtcNow;
            foreach (var (key, value) in values)
            {
                var row = context.StoreSettings.Find(key);
                if (row is null)
                {
                    context.StoreSettings.Add(new StoreSetting { SettingKey = key, SettingValue = value, UpdatedAt = now, UserId = AppDatabase.UserKey(staffId) });
                }
                else
                {
                    row.SettingValue = value;
                    row.UpdatedAt = now;
                    row.UserId = AppDatabase.UserKey(staffId);
                }
            }

            context.SaveChanges();
            _cache = null;
        }
    }

    private Dictionary<string, string> Load()
    {
        using var context = database.Open();
        return context.StoreSettings.AsNoTracking().ToDictionary(row => row.SettingKey, row => row.SettingValue, StringComparer.OrdinalIgnoreCase);
    }
}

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
    public const string CloseToTray = "close_to_tray";
    public const string ReturnWindowDays = "return_window_days";
    public const string ReceiptPrinter = "receipt_printer";
    public const string ReceiptPaperMillimetres = "receipt_paper_mm";
    public const string LabelPrinter = "label_printer";
    public const string LabelSize = "label_size";
    public const string LabelAutoPrint = "label_auto_print";
    public const string LabelBarcode = "label_barcode";
    public const string LabelFields = "label_fields";
    public const string DefaultLocation = "default_location_code";
}

/// <summary>The append-only trail of settings and staff changes (<c>dummy_audit_log.csv</c>): what changed, from what to what, who and when. It is kept but not shown in the app.</summary>
public interface IAuditLog
{
    void Append(IEnumerable<SettingChange> changes);

    IReadOnlyList<SettingChange> Read(SettingsSection section);
}

/// <summary>Settings and staff changes in <c>audit_logs</c> (append-only). The actor is whoever is signed in.</summary>
public sealed class DbAuditLog(IAppDatabase database, ISessionService session) : IAuditLog
{
    public void Append(IEnumerable<SettingChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var list = changes.ToList();
        if (list.Count == 0)
        {
            return;
        }

        using var context = database.Open();
        var actor = AppDatabase.UserKey(session.CurrentUser?.StaffId ?? 0);
        foreach (var change in list)
        {
            context.AuditLogs.Add(new AuditLog
            {
                EventType = "setting_changed",
                EntityName = change.Section.ToString(),
                FieldName = change.Field,
                OldValue = change.OldValue,
                NewValue = change.NewValue,
                UserId = actor,
                CreatedAt = change.At.UtcDateTime,
            });
        }

        context.SaveChanges();
    }

    public IReadOnlyList<SettingChange> Read(SettingsSection section)
    {
        using var context = database.Open();
        var name = section.ToString();
        var rows = (from log in context.AuditLogs.AsNoTracking()
                    where log.EventType == "setting_changed" && log.EntityName == name
                    join user in context.Users.AsNoTracking() on log.UserId equals user.UserId into users
                    from user in users.DefaultIfEmpty()
                    orderby log.CreatedAt descending, log.AuditLogId descending
                    select new { log, Who = user == null ? string.Empty : user.FullName }).ToList();
        return [.. rows.Select(row => new SettingChange(
            section,
            row.log.FieldName ?? string.Empty,
            row.log.OldValue,
            row.log.NewValue,
            row.Who,
            new DateTimeOffset(AppDatabase.Local(row.log.CreatedAt))))];
    }
}

public interface IExchangeRateStore
{
    ExchangeRateBook Load(string baseCurrency);

    void Append(string currency, decimal rate, DateTimeOffset effectiveAt, int staffId);
}

public sealed class DbExchangeRateStore(IAppDatabase database) : IExchangeRateStore
{
    public ExchangeRateBook Load(string baseCurrency)
    {
        var book = new ExchangeRateBook(baseCurrency);
        using var context = database.Open();
        var rows = (from rate in context.ExchangeRates.AsNoTracking()
                    join currency in context.Currencies.AsNoTracking() on rate.CurrencyId equals currency.CurrencyId
                    join user in context.Users.AsNoTracking() on rate.UserId equals user.UserId
                    orderby rate.RateId
                    select new { rate, currency.CurrencyCode, Who = user.FullName }).ToList();
        foreach (var row in rows)
        {
            book.Append(
                row.CurrencyCode,
                Scaled.ToDecimal(row.rate.RateToBase),
                new DateTimeOffset(AppDatabase.Local(row.rate.EffectiveAt)),
                row.Who,
                new DateTimeOffset(AppDatabase.Local(row.rate.CreatedAt)));
        }

        return book;
    }

    public void Append(string currency, decimal rate, DateTimeOffset effectiveAt, int staffId)
    {
        using var context = database.Open();
        context.ExchangeRates.Add(new ExchangeRate
        {
            CurrencyId = AppDatabase.CurrencyId(context, currency),
            RateToBase = Scaled.From(rate),
            EffectiveAt = effectiveAt.UtcDateTime,
            UserId = staffId,
            CreatedAt = DateTime.UtcNow,
        });
        context.SaveChanges();
    }
}

public sealed record UserPreferences(DisplayPreferences Display, AppLanguage? Language, ThemePreference Theme)
{
    /// <summary>What a person gets before saving anything: the default formats, the store language and the system theme.</summary>
    public static UserPreferences Default { get; } = new(DisplayPreferences.Default, null, ThemePreference.System);
}

public interface IUserPreferenceStore
{
    UserPreferences Load(int staffId);

    void Save(int staffId, UserPreferences preferences);
}

/// <summary>One <c>user_preferences</c> row per person; no row means the defaults (docs/technical/data-model.md).</summary>
public sealed class DbUserPreferenceStore(IAppDatabase database) : IUserPreferenceStore
{
    public UserPreferences Load(int staffId)
    {
        if (staffId == 0)
        {
            return UserPreferences.Default;
        }

        using var context = database.Open();
        var row = context.UserPreferences.AsNoTracking().FirstOrDefault(p => p.UserId == staffId);
        if (row is null)
        {
            return UserPreferences.Default;
        }

        var fallback = DisplayPreferences.Default;
        var display = new DisplayPreferences(
            Enum.GetValues<DateFormatChoice>().FirstOrDefault(c => DisplayPreferences.PatternOf(c) == row.DateFormat, fallback.DateFormat),
            Enum.GetValues<TimeFormatChoice>().FirstOrDefault(c => DisplayPreferences.PatternOf(c) == row.TimeFormat, fallback.TimeFormat),
            Enum.TryParse<WeekStart>(row.FirstDayOfWeek, true, out var week) ? week : fallback.FirstDayOfWeek,
            Math.Clamp(row.GlassFrostPercent, 0, 100),
            Math.Clamp(row.GlassTransparencyPercent, 0, 100));
        AppLanguage? language = row.AppLanguage.ToLowerInvariant() switch
        {
            "en" => AppLanguage.English,
            "es" => AppLanguage.Spanish,
            _ => null,
        };
        return new UserPreferences(display, language, Enum.TryParse<ThemePreference>(row.Theme, true, out var theme) ? theme : ThemePreference.System);
    }

    public void Save(int staffId, UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (staffId == 0)
        {
            return;
        }

        using var context = database.Open();
        var row = context.UserPreferences.Find(staffId);
        if (row is null)
        {
            row = new UserPreference { UserId = staffId };
            context.UserPreferences.Add(row);
        }

        row.AppLanguage = preferences.Language switch { AppLanguage.English => "en", AppLanguage.Spanish => "es", _ => string.Empty };
        row.Theme = preferences.Theme.ToString();
        row.DateFormat = DisplayPreferences.PatternOf(preferences.Display.DateFormat);
        row.TimeFormat = DisplayPreferences.PatternOf(preferences.Display.TimeFormat);
        row.FirstDayOfWeek = preferences.Display.FirstDayOfWeek.ToString();
        row.GlassFrostPercent = preferences.Display.GlassFrostPercent;
        row.GlassTransparencyPercent = preferences.Display.GlassTransparencyPercent;
        row.UpdatedAt = DateTime.UtcNow;
        context.SaveChanges();
    }
}
