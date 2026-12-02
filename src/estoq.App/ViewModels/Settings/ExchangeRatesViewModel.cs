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

    /// <summary>True when the typed rate differs from the saved one (the base currency is never edited).</summary>
    public bool IsEdited => IsNotBase && EditText.Trim() != SavedEditText;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    public void SetError(string message) => Error = message;

    partial void OnEditTextChanged(string value) => OnPropertyChanged(nameof(IsEdited));
}

/// <summary>
/// The Exchange rates section: the rate in force for each accepted currency. The rate field is editable; Enter saves it
/// Edits to several rates are kept while the person moves between fields and are saved together by the Settings Save changes
/// button as new rates (rates are appended, never overwritten, and every change is audited). Open to every role.
/// </summary>
public sealed partial class ExchangeRatesViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;
    private readonly IRateFeed _feed;

    public ExchangeRatesViewModel(ISettingsService settings, ILocalizer localizer, ISessionService session, IRateFeed feed)
    {
        _feed = feed;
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

    /// <summary>True while live rates are being fetched; the Refresh rates button waits.</summary>
    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    /// <summary>
    /// Refresh rates: fetches today's rates for the accepted currencies and types them into the rate fields. Nothing is saved;
    /// the person reviews them and presses Save changes. No connection and service errors each show a toast.
    /// </summary>
    [RelayCommand]
    private async Task RefreshRatesAsync()
    {
        if (IsRefreshing)
        {
            return;
        }

        var targets = Rows.Where(r => r.IsNotBase).ToList();
        if (targets.Count == 0 || BaseCurrency.Length == 0)
        {
            UserFeedback.Info("Toast_RatesNoCurrencies");
            return;
        }

        IsRefreshing = true;
        try
        {
            var result = await UserFeedback.RunAsync("Busy_RatesRefresh", () => _feed.GetRatesAsync(BaseCurrency));
            if (result.Status == RateFeedStatus.Offline)
            {
                UserFeedback.Error("Toast_RatesOffline");
                return;
            }

            var found = 0;
            if (result.Status == RateFeedStatus.Ok)
            {
                // The table may have been rebuilt while waiting, so the rows are looked up again.
                foreach (var row in Rows.Where(r => r.IsNotBase))
                {
                    if (result.Rates.TryGetValue(row.Code, out var rate) && rate > 0)
                    {
                        row.EditText = Math.Round(rate, 6).ToString("0.######", _localizer.Culture);
                        row.Error = string.Empty;
                        found++;
                    }
                }
            }

            if (result.Status == RateFeedStatus.Failed || found == 0)
            {
                UserFeedback.Error("Toast_RatesApiError");
                return;
            }

            UserFeedback.Info("Toast_RatesFetched");
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>True while any rate field holds an unsaved edit.</summary>
    public bool IsDirty => Rows.Any(row => row.IsEdited);

    public void Reset()
    {
        Refresh(keepEdits: false);
    }

    public void RefreshStrings() => Refresh();

    /// <summary>
    /// Validates every edited rate and saves them all as new rates. Returns false (saving nothing) when a rate is invalid;
    /// the field shows the error and keeps what was typed.
    /// </summary>
    public bool Apply()
    {
        var pending = new List<(string Code, decimal Rate)>();
        var valid = true;
        foreach (var row in Rows.Where(r => r.IsEdited))
        {
            var ok = ExchangeRateBook.TryParseRate(row.EditText, _localizer.Culture, out var rate)
                || ExchangeRateBook.TryParseRate(row.EditText, CultureInfo.InvariantCulture, out rate);
            if (ok)
            {
                row.Error = string.Empty;
                pending.Add((row.Code, rate));
            }
            else
            {
                row.Error = _localizer["Settings_RatesInvalid"];
                valid = false;
            }
        }

        if (!valid)
        {
            return false;
        }

        // Each saved rate refreshes the rows, so everything is parsed first and the list is applied from a snapshot.
        var now = DateTimeOffset.Now;
        foreach (var (code, rate) in pending)
        {
            if (!_settings.UpdateRate(code, rate, now))
            {
                Rows.FirstOrDefault(r => r.Code == code)?.SetError(_localizer["Settings_RatesInvalid"]);
                return false;
            }
        }

        Refresh(keepEdits: false);
        return true;
    }

    private void Refresh(bool keepEdits = true)
    {
        // Adding or removing a currency rebuilds the rows; rates typed but not saved yet stay in their fields.
        var pending = keepEdits
            ? Rows.Where(r => r.IsEdited).ToDictionary(r => r.Code, r => r.EditText)
            : [];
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

        foreach (var row in Rows)
        {
            if (pending.TryGetValue(row.Code, out var typed))
            {
                row.EditText = typed;
            }

            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RateRowViewModel.IsEdited))
                {
                    OnPropertyChanged(nameof(IsDirty));
                }
            };
        }

        OnPropertyChanged(nameof(IsDirty));
    }
}
