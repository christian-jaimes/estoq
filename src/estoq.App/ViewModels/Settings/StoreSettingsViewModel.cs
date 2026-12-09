using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.App.ViewModels.Setup;
using Estoq.Core.Labels;
using Estoq.Core.Receipts;
using Estoq.Core.Roles;
using Estoq.Core.Settings;
using Estoq.Core.Setup;
using Estoq.Core.SignIn;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.ViewModels.Settings;

/// <summary>
/// The Store section (mockup 10): logo, store details, currencies, tax and store language, plus the owner-only automatic
/// log out time. Same field rules as the setup wizard. Edits stay local until <see cref="Apply"/>.
/// </summary>
public sealed partial class StoreSettingsViewModel : ObservableObject, ICurrencyPicker
{

    private readonly ISettingsService _settings;
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;
    private readonly ILogoPickerService _picker;
    private StoreProfile _saved;
    private ReceiptPrinterSettings _savedPrinter = ReceiptPrinterSettings.Default;
    private LabelPrinterSettings _savedLabels = LabelPrinterSettings.Default;
    private TimeSpan _savedTimeout;
    private int _savedLowStock;
    private bool _savedCloseToTray = true;
    private bool _loading;

    public StoreSettingsViewModel(ISettingsService settings, ISessionService session, ILocalizer localizer, ILogoPickerService picker)
    {
        _settings = settings;
        _session = session;
        _localizer = localizer;
        _picker = picker;
        _saved = settings.GetStore();
        _savedTimeout = settings.InactivityTimeout;
        _savedLowStock = settings.LowStockThreshold;
        _savedCloseToTray = settings.CloseToTray;
        _savedPrinter = settings.GetReceiptPrinter();
        _savedLabels = settings.GetLabelPrinter();
        Accepted.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasAccepted));
            OnPropertyChanged(nameof(HasNoAccepted));
            OnPropertyChanged(nameof(IsDirty));
        };
    }

    public ObservableCollection<CountryItem> Countries { get; } = [];

    public IReadOnlyList<CurrencyItem> AllCurrencies => CurrencyCatalog.All;

    public ObservableCollection<CurrencyItem> Accepted { get; } = [];

    public ObservableCollection<CurrencyItem> Suggestions { get; } = [];

    /// <summary>First entry is "Windows default printer", then the installed printers.</summary>
    public ObservableCollection<string> PrinterChoices { get; } = [];

    /// <summary>Index into <see cref="PrinterChoices"/>.</summary>
    [ObservableProperty]
    public partial int PrinterIndex { get; set; }

    /// <summary>First entry is "Windows default printer", then the installed printers (the label printer list).</summary>
    public ObservableCollection<string> LabelPrinterChoices { get; } = [];

    /// <summary>Index into <see cref="LabelPrinterChoices"/>.</summary>
    [ObservableProperty]
    public partial int LabelPrinterIndex { get; set; }

    /// <summary>The sticker sizes on offer, as text (for example "50 × 25 mm").</summary>
    public IReadOnlyList<string> LabelSizeChoices { get; } = [.. LabelSize.Presets.Select(size => size.Display)];

    /// <summary>Index into <see cref="LabelSizeChoices"/>.</summary>
    [ObservableProperty]
    public partial int LabelSizeIndex { get; set; }

    /// <summary>Print labels automatically after products are added (needs a label printer chosen above).</summary>
    [ObservableProperty]
    public partial bool LabelAutoPrint { get; set; } = true;

    /// <summary>The barcodes a label can carry, as text: internal (default), SKU, supplier.</summary>
    public ObservableCollection<string> LabelBarcodeChoices { get; } = [];

    /// <summary>Index into <see cref="LabelBarcodeChoices"/> (the order of <see cref="LabelBarcodeSource"/>).</summary>
    [ObservableProperty]
    public partial int LabelBarcodeIndex { get; set; }

    // Which lines the label shows; the owner adds or removes each one.
    [ObservableProperty]
    public partial bool LabelShowName { get; set; } = true;

    [ObservableProperty]
    public partial bool LabelShowSize { get; set; } = true;

    [ObservableProperty]
    public partial bool LabelShowColour { get; set; } = true;

    [ObservableProperty]
    public partial bool LabelShowSku { get; set; }

    [ObservableProperty]
    public partial bool LabelShowPrice { get; set; } = true;

    [ObservableProperty]
    public partial bool LabelShowDigits { get; set; } = true;

    /// <summary>0 for 58 mm paper, 1 for 80 mm.</summary>
    [ObservableProperty]
    public partial int PaperIndex { get; set; } = 1;

    public bool HasAccepted => Accepted.Count > 0;

    public bool HasNoAccepted => Accepted.Count == 0;

    public string NoAcceptedText => _localizer.Format("Prefs_AcceptedNone", BaseCurrencyCode ?? Currencies.Default);

    [ObservableProperty]
    public partial string StoreName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TaxId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Address { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string City { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PostalCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? CountryCode { get; set; }

    [ObservableProperty]
    public partial string Phone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? BaseCurrencyCode { get; set; } = Currencies.Default;

    [ObservableProperty]
    public partial string TaxRateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool PricesIncludeTax { get; set; }

    public string TaxModeText => _localizer[PricesIncludeTax ? "Prefs_TaxIncludedOn" : "Prefs_TaxIncludedOff"];

    /// <summary>0 English, 1 Spanish.</summary>
    [ObservableProperty]
    public partial int StoreLanguageIndex { get; set; }

    [ObservableProperty]
    public partial string? LogoPath { get; set; }

    [ObservableProperty]
    public partial ImageSource? LogoPreview { get; set; }

    [ObservableProperty]
    public partial string LogoError { get; set; } = string.Empty;

    public bool HasLogo => LogoPath is not null;

    public bool HasNoLogo => LogoPath is null;

    public string LogoButtonText => _localizer[HasLogo ? "Store_ChangeLogo" : "Store_AddLogo"];

    // Automatic log out: owner only.
    [ObservableProperty]
    public partial bool CanEditTimeout { get; set; }

    // Close to tray: owner only. On (default) sends the app to the system tray when its window is closed; off exits.
    [ObservableProperty]
    public partial bool CanEditCloseToTray { get; set; }

    [ObservableProperty]
    public partial bool CloseToTray { get; set; } = true;

    /// <summary>Owners and managers set the low stock threshold.</summary>
    [ObservableProperty]
    public partial bool CanEditLowStock { get; set; }

    [ObservableProperty]
    public partial string TimeoutText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TimeoutError { get; set; } = string.Empty;

    // Low stock threshold: owners and managers (CanEditLowStock).
    [ObservableProperty]
    public partial string LowStockText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LowStockError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StoreNameError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EmailError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BaseCurrencyError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TaxRateError { get; set; } = string.Empty;

    public bool IsDirty => !_loading && (!ProfileFields().SequenceEqual(_saved.ToFields()) || TimeoutMinutesOrSaved() != _savedTimeout.TotalMinutes
        || LowStockOrSaved() != _savedLowStock || CloseToTrayOrSaved() != _savedCloseToTray || !PrinterChoice().ToFields().SequenceEqual(_savedPrinter.ToFields())
        || !LabelChoice().ToFields().SequenceEqual(_savedLabels.ToFields()));

    /// <summary>Loads the saved store details and drops unsaved edits.</summary>
    public void Reset()
    {
        _loading = true;
        _saved = _settings.GetStore();
        _savedTimeout = _settings.InactivityTimeout;
        _savedLowStock = _settings.LowStockThreshold;
        _savedCloseToTray = _settings.CloseToTray;
        _savedPrinter = _settings.GetReceiptPrinter();
        _savedLabels = _settings.GetLabelPrinter();
        BuildCountries();
        BuildPrinters(_savedPrinter.PrinterName);
        BuildLabelPrinters(_savedLabels.PrinterName);
        LabelSizeIndex = Math.Max(0, LabelSize.Presets.ToList().FindIndex(size => size == _savedLabels.Size));
        LabelAutoPrint = _savedLabels.AutoPrint;
        BuildLabelBarcodeChoices();
        LabelBarcodeIndex = (int)_savedLabels.BarcodeSource;
        var fields = _savedLabels.Fields;
        LabelShowName = fields.Name;
        LabelShowSize = fields.Size;
        LabelShowColour = fields.Colour;
        LabelShowSku = fields.Sku;
        LabelShowPrice = fields.Price;
        LabelShowDigits = fields.BarcodeText;
        PaperIndex = _savedPrinter.Paper == ReceiptWidth.Mm58 ? 0 : 1;
        StoreName = _saved.Name;
        TaxId = _saved.TaxId;
        Address = _saved.Address;
        City = _saved.City;
        PostalCode = _saved.PostalCode;
        CountryCode = _saved.CountryCode;
        Phone = _saved.Phone;
        Email = _saved.Email;
        BaseCurrencyCode = _saved.BaseCurrency;
        Accepted.Clear();
        foreach (var code in _saved.AcceptedCurrencies)
        {
            Accepted.Add(CurrencyCatalog.Find(code) ?? new CurrencyItem(code, code));
        }

        TaxRateText = _saved.TaxRate.Percent.ToString("0.##", _localizer.Culture);
        PricesIncludeTax = _saved.TaxMode == TaxMode.Included;
        StoreLanguageIndex = _saved.StoreLanguage == AppLanguage.Spanish ? 1 : 0;
        LogoPath = _saved.LogoPath;
        LogoPreview = null;
        LogoError = string.Empty;
        CanEditTimeout = _session.Role == UserRole.Owner;
        CanEditLowStock = _session.Role is UserRole.Owner or UserRole.Manager;
        CanEditCloseToTray = _session.Role == UserRole.Owner;
        CloseToTray = _savedCloseToTray;
        TimeoutText = _savedTimeout.TotalMinutes.ToString("0.##", _localizer.Culture);
        LowStockText = _savedLowStock.ToString(_localizer.Culture);
        StoreNameError = EmailError = BaseCurrencyError = TaxRateError = TimeoutError = LowStockError = string.Empty;
        Suggestions.Clear();
        _loading = false;
        RefreshLabelPreview();
        OnPropertyChanged(nameof(NoAcceptedText));
        OnPropertyChanged(nameof(IsDirty));
        _ = LoadPreviewAsync();
    }

    public void RefreshStrings()
    {
        BuildCountries();
        var keep = PrinterChoice().PrinterName;
        var keepLabels = LabelChoice().PrinterName;
        _loading = true;
        BuildPrinters(keep);
        BuildLabelPrinters(keepLabels);
        var keepBarcode = LabelBarcodeIndex;
        BuildLabelBarcodeChoices();
        LabelBarcodeIndex = keepBarcode;
        _loading = false;
        RefreshLabelPreview();
        OnPropertyChanged(nameof(TaxModeText));
        OnPropertyChanged(nameof(NoAcceptedText));
        OnPropertyChanged(nameof(LogoButtonText));
    }

    /// <summary>Checks the fields; shows errors and returns false when something is wrong.</summary>
    public bool Validate()
    {
        var name = StoreRules.ValidateName(StoreName);
        var email = StoreRules.ValidateEmail(Email);
        var currency = Currencies.IsValidCode(BaseCurrencyCode) ? ValidationCode.None : ValidationCode.InvalidCurrency;
        var tax = TryParseRate(out _) ? ValidationCode.None : ValidationCode.InvalidTaxRate;
        StoreNameError = Describe(name);
        EmailError = Describe(email);
        BaseCurrencyError = Describe(currency);
        TaxRateError = Describe(tax);
        var timeoutOk = !CanEditTimeout || TimeoutIsValid();
        TimeoutError = timeoutOk ? string.Empty : _localizer.Format("Settings_TimeoutInvalid",
            (int)InactivityPolicy.MinTimeout.TotalMinutes, (int)InactivityPolicy.MaxTimeout.TotalMinutes);
        var lowStockOk = !CanEditLowStock || LowStockIsValid();
        LowStockError = lowStockOk ? string.Empty : _localizer.Format("Settings_LowStockInvalid", LowStockPolicy.MinThreshold, LowStockPolicy.MaxThreshold);
        return name == ValidationCode.None && email == ValidationCode.None && currency == ValidationCode.None
            && tax == ValidationCode.None && timeoutOk && lowStockOk;
    }

    /// <summary>Saves the store details and, for the owner, the log out time.</summary>
    public bool Apply()
    {
        if (_settings.SaveStore(BuildProfile()) != ValidationCode.None)
        {
            return false;
        }

        if (CanEditTimeout && TimeoutIsValid())
        {
            _settings.SaveInactivityTimeout(TimeSpan.FromMinutes(TimeoutMinutes()));
        }

        if (CanEditLowStock && LowStockIsValid())
        {
            _settings.SaveLowStockThreshold(LowStockValue());
        }

        if (CanEditCloseToTray)
        {
            _settings.SaveCloseToTray(CloseToTray);
        }

        _settings.SaveReceiptPrinter(PrinterChoice());
        _settings.SaveLabelPrinter(LabelChoice());

        // What was just saved is the new baseline, so the form is clean and Save changes turns back off.
        _saved = _settings.GetStore();
        _savedTimeout = _settings.InactivityTimeout;
        _savedLowStock = _settings.LowStockThreshold;
        _savedCloseToTray = _settings.CloseToTray;
        _savedPrinter = _settings.GetReceiptPrinter();
        _savedLabels = _settings.GetLabelPrinter();
        Touch();
        return true;
    }

    public void UpdateSuggestions(string? text)
    {
        var query = text?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            Suggestions.SyncWith([]);
            return;
        }

        Suggestions.SyncWith(CurrencyCatalog.Search(query, Accepted.Select(item => item.Code).Append(BaseCurrencyCode).OfType<string>()));
    }

    public void AddCurrency(CurrencyItem item)
    {
        if (item.Code != BaseCurrencyCode && Accepted.All(added => added.Code != item.Code))
        {
            Accepted.Add(item);
        }
    }

    public void AddBestMatch(string? text)
    {
        UpdateSuggestions(text);
        if (Suggestions.FirstOrDefault() is { } best)
        {
            AddCurrency(best);
        }
    }

    public void RemoveCurrency(string? code)
    {
        if (Accepted.FirstOrDefault(item => item.Code == code) is { } item)
        {
            Accepted.Remove(item);
        }
    }

    [RelayCommand]
    private async Task PickLogoAsync()
    {
        var picked = await _picker.PickAsync();
        if (picked is null)
        {
            return;
        }

        var problem = SetupRules.ValidateLogo(picked.FileName, picked.SizeInBytes);
        if (problem != ValidationCode.None)
        {
            LogoError = _localizer[$"Error_{problem}"];
            return;
        }

        LogoError = string.Empty;
        LogoPreview = await _picker.LoadPreviewAsync(picked.Path);
        LogoPath = picked.Path;
    }

    [RelayCommand]
    private void RemoveLogo()
    {
        LogoPath = null;
        LogoPreview = null;
        LogoError = string.Empty;
    }

    /// <summary>The store language last saved (or loaded): the language the whole app follows.</summary>
    public AppLanguage SavedLanguage => _saved.StoreLanguage;

    private StoreProfile BuildProfile() => new(
        StoreName,
        TaxId.Trim(),
        Address.Trim(),
        City.Trim(),
        PostalCode.Trim(),
        CountryCode,
        Phone.Trim(),
        Email.Trim(),
        BaseCurrencyCode ?? Currencies.Default,
        Currencies.NormalizeAccepted(BaseCurrencyCode ?? Currencies.Default, Accepted.Select(item => item.Code)),
        TryParseRate(out var rate) ? rate : _saved.TaxRate,
        PricesIncludeTax ? TaxMode.Included : TaxMode.Excluded,
        StoreLanguageIndex == 1 ? AppLanguage.Spanish : AppLanguage.English,
        LogoPath);

    private ReceiptPrinterSettings PrinterChoice() => new(
        PrinterIndex > 0 && PrinterIndex < PrinterChoices.Count ? PrinterChoices[PrinterIndex] : string.Empty,
        PaperIndex == 0 ? ReceiptWidth.Mm58 : ReceiptWidth.Mm80);

    private LabelPrinterSettings LabelChoice() => new(
        LabelPrinterIndex > 0 && LabelPrinterIndex < LabelPrinterChoices.Count ? LabelPrinterChoices[LabelPrinterIndex] : string.Empty,
        LabelSizeIndex >= 0 && LabelSizeIndex < LabelSize.Presets.Count ? LabelSize.Presets[LabelSizeIndex] : LabelSize.Default,
        LabelAutoPrint,
        Enum.IsDefined(typeof(LabelBarcodeSource), LabelBarcodeIndex) ? (LabelBarcodeSource)LabelBarcodeIndex : LabelBarcodeSource.Internal,
        new LabelContent(LabelShowName, LabelShowSize, LabelShowColour, LabelShowSku, LabelShowPrice, LabelShowDigits));

    private void BuildLabelBarcodeChoices()
    {
        LabelBarcodeChoices.Clear();
        foreach (var key in new[] { "Store_LabelBarcodeInternal", "Store_LabelBarcodeSku", "Store_LabelBarcodeSupplier" })
        {
            LabelBarcodeChoices.Add(_localizer[key]);
        }
    }

    /// <summary>Lists the installed printers; a saved printer that is not installed right now stays in the list so it is not lost.</summary>
    private void BuildPrinters(string selectedName) => PrinterIndex = FillPrinters(PrinterChoices, selectedName);

    private void BuildLabelPrinters(string selectedName) => LabelPrinterIndex = FillPrinters(LabelPrinterChoices, selectedName);

    private int FillPrinters(ObservableCollection<string> choices, string selectedName)
    {
        var installed = PrinterCatalog.Installed().ToList();
        if (!string.IsNullOrWhiteSpace(selectedName) && !installed.Contains(selectedName, StringComparer.OrdinalIgnoreCase))
        {
            installed.Add(selectedName);
        }

        choices.Clear();
        choices.Add(_localizer["Store_PrinterDefault"]);
        foreach (var name in installed)
        {
            choices.Add(name);
        }

        var index = string.IsNullOrWhiteSpace(selectedName)
            ? 0
            : choices.ToList().FindIndex(name => string.Equals(name, selectedName, StringComparison.OrdinalIgnoreCase));
        return Math.Max(0, index);
    }

    private IReadOnlyDictionary<string, string> ProfileFields() => BuildProfile().ToFields();

    private bool TryParseRate(out TaxRate rate) =>
        TaxRate.TryParse(TaxRateText, _localizer.Culture, out rate) || TaxRate.TryParse(TaxRateText, CultureInfo.InvariantCulture, out rate);

    private bool TimeoutIsValid() =>
        double.TryParse(TimeoutText, NumberStyles.AllowDecimalPoint, _localizer.Culture, out var minutes)
        && minutes == Math.Floor(minutes) && InactivityPolicy.IsValidTimeout(TimeSpan.FromMinutes(minutes));

    private double TimeoutMinutes() =>
        double.TryParse(TimeoutText, NumberStyles.AllowDecimalPoint, _localizer.Culture, out var minutes) ? minutes : _savedTimeout.TotalMinutes;

    private bool LowStockIsValid() =>
        int.TryParse(LowStockText, NumberStyles.None, _localizer.Culture, out var value) && LowStockPolicy.IsValid(value);

    private int LowStockValue() =>
        int.TryParse(LowStockText, NumberStyles.None, _localizer.Culture, out var value) ? value : _savedLowStock;

    private bool CloseToTrayOrSaved() => CanEditCloseToTray ? CloseToTray : _savedCloseToTray;

    private int LowStockOrSaved() => CanEditLowStock ? LowStockValue() : _savedLowStock;

    private double TimeoutMinutesOrSaved() => CanEditTimeout ? TimeoutMinutes() : _savedTimeout.TotalMinutes;

    private string Describe(ValidationCode code) => code == ValidationCode.None ? string.Empty : _localizer[$"Error_{code}"];

    private void BuildCountries()
    {
        var selected = CountryCode;
        var items = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name))
            .Where(region => region.TwoLetterISORegionName.Length == 2 && !char.IsDigit(region.TwoLetterISORegionName[0]))
            .GroupBy(region => region.TwoLetterISORegionName)
            .Select(group => new CountryItem(group.Key, group.First().DisplayName))
            .OrderBy(country => country.Name, StringComparer.Create(_localizer.Culture, ignoreCase: true));
        Countries.Clear();
        foreach (var item in items)
        {
            Countries.Add(item);
        }

        CountryCode = selected;
    }

    private async Task LoadPreviewAsync()
    {
        if (LogoPath is { } path)
        {
            LogoPreview = await _picker.LoadPreviewAsync(path);
        }
    }

    private void Touch()
    {
        OnPropertyChanged(nameof(IsDirty));
        RefreshLabelPreview();
    }

    /// <summary>
    /// The sticker as it would print with the choices on screen: the real layout (<see cref="LabelLayout"/>) built from a sample
    /// variant, so the mock-up follows every switch, the size and the barcode choice, and the language of the captions.
    /// </summary>
    public LabelLayout? LabelPreviewLayout { get; private set; }

    /// <summary>The size of the sticker in the mock-up, for example "50 × 25 mm".</summary>
    public string LabelPreviewSizeText => LabelChoice().Size.Display;

    private void RefreshLabelPreview()
    {
        var options = LabelChoice();
        var sample = new LabelSource(
            _localizer["Labels_SampleName"], _localizer["Labels_SampleSize"], _localizer["Labels_SampleColour"], "HSC-NVY-M",
            Estoq.Core.Products.InternalBarcode.FromSequence(47087), "7141768612869", "$104.99");
        var captions = new LabelCaptions(_localizer["Labels_Size"], _localizer["Labels_Colour"], _localizer["Labels_Sku"], _localizer["Labels_Price"]);
        LabelPreviewLayout = LabelLayout.Build(options.Size, sample.ToData(options, captions));
        OnPropertyChanged(nameof(LabelPreviewLayout));
        OnPropertyChanged(nameof(LabelPreviewSizeText));
    }

    partial void OnStoreNameChanged(string value) { StoreNameError = string.Empty; Touch(); }

    partial void OnEmailChanged(string value) { EmailError = string.Empty; Touch(); }

    partial void OnTaxRateTextChanged(string value) { TaxRateError = string.Empty; Touch(); }

    partial void OnTaxIdChanged(string value) => Touch();

    partial void OnAddressChanged(string value) => Touch();

    partial void OnCityChanged(string value) => Touch();

    partial void OnPostalCodeChanged(string value) => Touch();

    partial void OnCountryCodeChanged(string? value) => Touch();

    partial void OnPhoneChanged(string value) => Touch();

    partial void OnPrinterIndexChanged(int value) => Touch();

    partial void OnPaperIndexChanged(int value) => Touch();

    partial void OnLabelPrinterIndexChanged(int value) => Touch();

    partial void OnLabelSizeIndexChanged(int value) => Touch();

    partial void OnLabelAutoPrintChanged(bool value) => Touch();

    partial void OnLabelBarcodeIndexChanged(int value) => Touch();

    partial void OnLabelShowNameChanged(bool value) => Touch();

    partial void OnLabelShowSizeChanged(bool value) => Touch();

    partial void OnLabelShowColourChanged(bool value) => Touch();

    partial void OnLabelShowSkuChanged(bool value) => Touch();

    partial void OnLabelShowPriceChanged(bool value) => Touch();

    partial void OnLabelShowDigitsChanged(bool value) => Touch();

    partial void OnStoreLanguageIndexChanged(int value) => Touch();

    partial void OnCloseToTrayChanged(bool value) => Touch();

    partial void OnLowStockTextChanged(string value) { LowStockError = string.Empty; Touch(); }

    partial void OnTimeoutTextChanged(string value) { TimeoutError = string.Empty; Touch(); }

    partial void OnPricesIncludeTaxChanged(bool value)
    {
        OnPropertyChanged(nameof(TaxModeText));
        Touch();
    }

    partial void OnLogoPathChanged(string? value)
    {
        OnPropertyChanged(nameof(HasLogo));
        OnPropertyChanged(nameof(HasNoLogo));
        OnPropertyChanged(nameof(LogoButtonText));
        Touch();
    }

    partial void OnBaseCurrencyCodeChanged(string? value)
    {
        if (Accepted.FirstOrDefault(item => item.Code == value) is { } clash)
        {
            Accepted.Remove(clash);
        }

        BaseCurrencyError = string.Empty;
        OnPropertyChanged(nameof(NoAcceptedText));
        Touch();
    }
}
