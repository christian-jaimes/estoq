using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Settings;

namespace Estoq.App.ViewModels.Settings;

/// <summary>One currency in the Exchange rates table. The rate of a non-base currency is edited in place.</summary>
public sealed partial class RateRowViewModel : ObservableObject
{
    public RateRowViewModel(string code, string name, bool isBase, string rateText, string editText, string hint, string updatedText, string byText, bool isAlternate, bool canRemove)
    {
        Code = code;
        Name = name;
        IsBase = isBase;
        IsNotBase = !isBase;
        SavedText = rateText;
        SavedEditText = editText;
        EditText = editText;
        Hint = hint;
        UpdatedText = updatedText;
        ByText = byText;
        IsAlternateRow = isAlternate;
        CanRemove = canRemove;
    }

    public string Code { get; }

    public string Name { get; }

    public bool IsBase { get; }

    public bool IsNotBase { get; }

    /// <summary>The rate in force, as shown for the base currency and kept as the value to go back to.</summary>
    public string SavedText { get; }

    public string SavedEditText { get; }

    /// <summary>"New rate: EUR per 1 USD", for the tooltip and screen readers.</summary>
    public string Hint { get; }

    public string UpdatedText { get; }

    public string ByText { get; }

    public bool IsAlternateRow { get; }

    /// <summary>True for managers and owners on a non-base currency: the row has a Remove button.</summary>
    public bool CanRemove { get; }

    /// <summary>What is typed in the rate field.</summary>
    [ObservableProperty]
    public partial string EditText { get; set; }

    [ObservableProperty]
    public partial string Error { get; set; } = string.Empty;

    public bool HasError => Error.Length > 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));
}

/// <summary>
/// The Exchange rates section: the rate in force for each accepted currency. The rate field is editable; Enter saves it
/// at once as a new rate (rates are appended, never overwritten, and every change is audited). Open to every role.
/// </summary>
public sealed partial class ExchangeRatesViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;

    public ExchangeRatesViewModel(ISettingsService settings, ILocalizer localizer, ISessionService session)
    {
        _settings = settings;
        _localizer = localizer;
        _session = session;
        _settings.Changed += (_, _) => Refresh();
    }

    private const int MaxSuggestions = 8;

    public ObservableCollection<RateRowViewModel> Rows { get; } = [];

    /// <summary>Currencies matching the search box that are not accepted yet.</summary>
    public ObservableCollection<CurrencyItem> Suggestions { get; } = [];

    /// <summary>Adding and removing currencies changes the store's accepted currencies, so it is for managers and owners.</summary>
    public bool CanManageCurrencies => SettingsSections.CanOpen(_session.Role, SettingsSection.Store);

    public void UpdateSuggestions(string? text)
    {
        var query = text?.Trim() ?? string.Empty;
        if (query.Length == 0 || !CanManageCurrencies)
        {
            Suggestions.SyncWith([]);
            return;
        }

        var accepted = _settings.CurrentRates().Select(r => r.Currency).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matches = CurrencyCatalog.All
            .Where(item => !accepted.Contains(item.Code))
            .Where(item => item.Code.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.Code.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .ThenBy(item => item.Code, StringComparer.Ordinal)
            .Take(MaxSuggestions);
        Suggestions.SyncWith(matches);
    }

    /// <summary>Starts accepting the chosen currency; it appears as a new row with no rate yet.</summary>
    public void AddCurrency(CurrencyItem item) => _settings.AddAcceptedCurrency(item.Code);

    public void AddBestMatch(string? text)
    {
        UpdateSuggestions(text);
        if (Suggestions.FirstOrDefault() is { } best)
        {
            AddCurrency(best);
        }
    }

    [RelayCommand]
    private void RemoveCurrency(RateRowViewModel? row)
    {
        if (row is { IsNotBase: true })
        {
            _settings.RemoveAcceptedCurrency(row.Code);
        }
    }

    [ObservableProperty]
    public partial string BaseCurrency { get; set; } = string.Empty;

    public void Reset() => Refresh();

    public void RefreshStrings() => Refresh();

    /// <summary>Enter in a rate field: validates and saves the typed rate.</summary>
    [RelayCommand]
    private void CommitRate(RateRowViewModel? row)
    {
        if (row is null || row.IsBase || row.EditText.Trim() == row.SavedEditText)
        {
            return;
        }

        var ok = ExchangeRateBook.TryParseRate(row.EditText, _localizer.Culture, out var rate)
            || ExchangeRateBook.TryParseRate(row.EditText, CultureInfo.InvariantCulture, out rate);
        if (!ok || !_settings.UpdateRate(row.Code, rate, DateTimeOffset.Now))
        {
            row.Error = _localizer["Settings_RatesInvalid"];
            return;
        }

        row.Error = string.Empty;
        UserFeedback.Success("Toast_RateSaved");
    }

    /// <summary>The field lost focus without Enter: the saved rate comes back.</summary>
    [RelayCommand]
    private void RevertRate(RateRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        row.EditText = row.SavedEditText;
        row.Error = string.Empty;
    }

    private void Refresh()
    {
        var rates = _settings.CurrentRates();
        BaseCurrency = rates.FirstOrDefault(r => r.IsBase)?.Currency ?? string.Empty;
        OnPropertyChanged(nameof(CanManageCurrencies));

        Rows.Clear();
        var index = 0;
        foreach (var rate in rates)
        {
            var name = CurrencyCatalog.Find(rate.Currency)?.Name ?? rate.Currency;
            if (rate.IsBase)
            {
                Rows.Add(new RateRowViewModel(rate.Currency, name, true, "1", "1", string.Empty, string.Empty, string.Empty, index % 2 == 1, false));
            }
            else
            {
                var text = rate.Entry?.Rate.ToString("0.######", _localizer.Culture) ?? string.Empty;
                Rows.Add(new RateRowViewModel(
                    rate.Currency,
                    name,
                    false,
                    text,
                    text,
                    _localizer.Format("Settings_RatesNewRateFor", rate.Currency, BaseCurrency),
                    rate.Entry is null ? _localizer["Settings_RatesNotSet"] : rate.Entry.EffectiveAt.ToLocalTime().ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                    rate.Entry?.SetBy ?? string.Empty,
                    index % 2 == 1,
                    CanManageCurrencies));
            }

            index++;
        }
    }
}
