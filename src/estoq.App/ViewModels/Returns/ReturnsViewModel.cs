using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.App.ViewModels.AddProduct;
using Estoq.App.ViewModels.PointOfSale;
using Estoq.Core.Returns;
using Estoq.Core.Sales;

namespace Estoq.App.ViewModels.Returns;

/// <summary>
/// The Returns pop-up (F4, docs/features/returns-and-voids.md): find the original sale by receipt number (or return without
/// one), tick the items and quantities, pick Return or Exchange mode (Exchange also searches the new items), and save. The rules live in <see cref="ReturnRules"/>.
/// </summary>
public sealed partial class ReturnsViewModel : ObservableObject
{
    private const int MaxSuggestions = 6;

    private readonly IReturnsService _service;
    private readonly IPointOfSaleService _pointOfSale;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _display;
    private readonly IProductImages _images;
    private readonly SaleCart _newItems = new();
    private SaleSettings _settings;
    private SettledSale? _sale;
    private bool _isResetting;
    private bool _isSaving;

    // The return the confirmation is showing: built when it opens, written only when Confirm is pressed.
    private ReturnRequest? _pendingRequest;
    private bool _pendingExchange;
    private decimal _pendingBalance;
    private decimal _pendingRefund;

    public ReturnsViewModel(IReturnsService service, IPointOfSaleService pointOfSale, ILocalizer localizer, IDisplayFormat display, IProductImages images)
    {
        _display = display;
        _images = images;
        _service = service;
        _pointOfSale = pointOfSale;
        _localizer = localizer;
        _settings = pointOfSale.GetSettings();
        SelectedCurrency = _settings.Rates.BaseCurrency;
        RebuildCurrencies();
        _localizer.LanguageChanged += (_, _) => RefreshText();
        Recalculate();
    }

    private string? _pendingReceipt;

    /// <summary>Raised when the confirmation's Close button is pressed; the pop-up closes.</summary>
    public event EventHandler? CloseRequested;

    public ObservableCollection<ReturnLineViewModel> Lines { get; } = [];

    public ObservableCollection<ExchangeLineViewModel> ExchangeLines { get; } = [];

    /// <summary>The currency chips in the pop-up header: the currency the refund or balance is handed over in (gold = selected).</summary>
    public ObservableCollection<CurrencyChipViewModel> Currencies { get; } = [];

    /// <summary>Matches shown under the exchange search box.</summary>
    public ObservableCollection<SaleVariant> ExchangeSuggestions { get; } = [];

    /// <summary>The receipt search dropdown: sales whose number contains what is typed.</summary>
    public ObservableCollection<ReceiptSuggestion> ReceiptSuggestions { get; } = [];

    public void UpdateReceiptSuggestions(string text)
    {
        var culture = _localizer.Culture;
        var currency = _settings.Rates.BaseCurrency;
        ReceiptSuggestions.SyncWith(_service.SearchSales(text, MaxSuggestions).Select(sale => new ReceiptSuggestion(
                sale.Number,
                _localizer.Format("Sales_ReceiptTitle", sale.Number),
                _localizer.Format(
                    "Search_ReceiptLine",
                    _display.Date(sale.Date),
                    sale.Lines.Sum(line => line.QuantitySold).ToString("N0", culture),
                    CurrencyFormat.Amount(sale.Total, currency, culture)))));
    }

    /// <summary>Picks a receipt from the dropdown (or a typed number): fills the box and looks the sale up.</summary>
    public void ChooseReceipt(string number)
    {
        ReceiptText = number;
        ReceiptSuggestions.Clear();
        FindSale();
    }

    public ObservableCollection<AddedItemViewModel> DoneReturned { get; } = [];

    public ObservableCollection<AddedItemViewModel> DoneTaken { get; } = [];

    [ObservableProperty]
    public partial string ReceiptText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReturnScanText { get; set; } = string.Empty;

    /// <summary>Why a scanned or searched item could not be added (shown under the search box in use).</summary>
    [ObservableProperty]
    public partial string ScanError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LookupError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSale { get; set; }

    /// <summary>True while returning without a receipt: items come from the catalog at today's price.</summary>
    [ObservableProperty]
    public partial bool IsNoReceipt { get; set; }

    [ObservableProperty]
    public partial string SaleNumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SaleDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsExchange { get; set; }

    /// <summary>0 means no reason; 1 to 5 follow <see cref="ReturnReason"/>.</summary>
    [ObservableProperty]
    public partial int ReasonIndex { get; set; }

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? SelectedCurrency { get; set; }

    /// <summary>Title of the first items table: the items to return, or the receipt items to exchange.</summary>
    [ObservableProperty]
    public partial string ItemsTitle { get; set; } = string.Empty;

    /// <summary>The summary's first two figures (items and subtotal, or credit and new items); the third is the amount.</summary>
    [ObservableProperty]
    public partial string Kpi1Label { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Kpi1Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Kpi2Label { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Kpi2Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AmountLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    /// <summary>The amount in the chosen currency; empty while that is the base currency.</summary>
    [ObservableProperty]
    public partial string SettleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CappedNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanSave { get; set; }

    [ObservableProperty]
    public partial string PrimaryText { get; set; } = string.Empty;

    /// <summary>True while the confirmation overlay is showing, before and after the save.</summary>
    [ObservableProperty]
    public partial bool IsReviewOpen { get; set; }

    /// <summary>Where the confirmation is: reviewing the summary, the saved check, or done.</summary>
    [ObservableProperty]
    public partial ReturnConfirmPhase ConfirmPhase { get; set; } = ReturnConfirmPhase.Review;

    public bool IsReviewing => ConfirmPhase == ReturnConfirmPhase.Review;

    public bool IsSavedCheck => ConfirmPhase == ReturnConfirmPhase.Saved;

    public bool IsDone => ConfirmPhase == ReturnConfirmPhase.Done;

    /// <summary>True once the return is written (check or done).</summary>
    public bool IsSaved => ConfirmPhase != ReturnConfirmPhase.Review;

    [ObservableProperty]
    public partial string ReviewTitle { get; set; } = string.Empty;

    /// <summary>The return number; empty until the return is saved.</summary>
    [ObservableProperty]
    public partial string DoneNumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneAmountLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneAmountText { get; set; } = string.Empty;

    /// <summary>True once a sale is found or "No receipt" is chosen: the items card shows rows instead of the prompt.</summary>
    public bool HasItemsSource => HasSale || IsNoReceipt;

    /// <summary>Empty state: no sale chosen and not returning without a receipt.</summary>
    public bool IsNoSaleYet => !HasItemsSource;

    /// <summary>Empty state: returning without a receipt and no item added yet.</summary>
    public bool IsNoReceiptEmpty => IsNoReceipt && !HasLines;

    public bool IsRefund => !IsExchange;

    public bool HasDoneNumber => DoneNumberText.Length > 0;

    public bool HasLookupError => LookupError.Length > 0;

    public bool HasScanError => ScanError.Length > 0;

    public bool HasCappedNote => CappedNote.Length > 0;

    public bool ShowSettle => SettleText.Length > 0;

    public bool HasLines => Lines.Count > 0;

    public bool HasExchangeLines => ExchangeLines.Count > 0;

    public bool ShowDoneTaken => DoneTaken.Count > 0;

    /// <summary>Makes the next Reset look this receipt up straight away (used by "Return items" on the Sales page).</summary>
    public void PreloadReceipt(string receiptNumber) => _pendingReceipt = receiptNumber;

    /// <summary>Starts a fresh return: nothing found, nothing ticked, Return mode selected.</summary>
    public void Reset()
    {
        _isResetting = true;
        _settings = _pointOfSale.GetSettings();
        SelectedCurrency = _settings.Rates.BaseCurrency;
        RebuildCurrencies();

        _sale = null;
        _newItems.Clear();
        Lines.Clear();
        ExchangeLines.Clear();
        DoneReturned.Clear();
        DoneTaken.Clear();
        ReceiptText = string.Empty;
        ReturnScanText = string.Empty;
        ExchangeSuggestions.Clear();
        ScanError = string.Empty;
        LookupError = string.Empty;
        HasSale = false;
        IsNoReceipt = false;
        SaleNumberText = string.Empty;
        SaleDateText = string.Empty;
        IsExchange = false;
        ReasonIndex = 0;
        Note = string.Empty;
        IsReviewOpen = false;
        ConfirmPhase = ReturnConfirmPhase.Review;
        DoneNumberText = string.Empty;
        _pendingRequest = null;
        _isResetting = false;
        Recalculate();

        if (_pendingReceipt is { } pending)
        {
            _pendingReceipt = null;
            ReceiptText = pending;
            FindSale();
        }
    }

    [RelayCommand]
    private void FindSale()
    {
        LookupError = string.Empty;
        var text = ReceiptText.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var sale = _service.FindSale(text);
        if (sale is null)
        {
            LookupError = _localizer["Ret_ErrNotFound"];
            return;
        }

        if (!ReturnRules.IsWithinWindow(sale.Date, DateTime.Now, _service.ReturnWindowDays))
        {
            LookupError = _localizer.Format("Ret_ErrWindow", _service.ReturnWindowDays ?? 0);
            return;
        }

        _sale = sale;
        HasSale = true;
        SaleNumberText = $"#{sale.Number}";
        SaleDateText = _display.DateAndTime(sale.Date);
        Lines.Clear();
        var ticked = false;
        foreach (var line in sale.Lines)
        {
            // Lines already returned stay in the table, disabled and marked, so the same item cannot be returned twice.
            var row = new ReturnLineViewModel(Lines.Count + 1, line.VariantId, line.Name, line.Detail, line.Sku, line.UnitPrice,
                line.Returnable, !ticked && line.Returnable > 0, FormatBase, Recalculate, line.QuantityReturned, line.QuantitySold,
                _images.ThumbnailOfVariant(line.VariantId), _images.InitialOfVariant(line.VariantId), _images.ColourHexOfVariant(line.VariantId));
            ticked |= row.IsSelected;
            Lines.Add(row);
        }

        RefreshLineStatus();

        Recalculate();
    }

    [RelayCommand]
    private void StartNoReceipt()
    {
        LookupError = string.Empty;
        ScanError = string.Empty;
        _sale = null;
        HasSale = false;
        IsNoReceipt = true;
        Lines.Clear();
        Recalculate();
    }

    /// <summary>Back to the receipt lookup, dropping the found sale or the no-receipt items.</summary>
    [RelayCommand]
    private void ChangeSale()
    {
        _sale = null;
        HasSale = false;
        IsNoReceipt = false;
        LookupError = string.Empty;
        ScanError = string.Empty;
        ReturnScanText = string.Empty;
        Lines.Clear();
        Recalculate();
    }

    [RelayCommand]
    private void SelectRefund() => IsExchange = false;

    [RelayCommand]
    private void SelectExchange() => IsExchange = true;

    /// <summary>Enter in the scan box (return without a receipt): adds the item at today's price.</summary>
    [RelayCommand]
    private void ScanReturnItem() => ScanReturnCode(false);

    /// <summary>Adds the item the return scan box names; a scanned barcode (<paramref name="exactOnly"/>) must match a barcode or SKU exactly.</summary>
    public void ScanReturnCode(bool exactOnly)
    {
        var variant = Find(ReturnScanText, exactOnly);
        if (variant is null)
        {
            ScanError = ReturnScanText.Trim().Length == 0 ? string.Empty : _localizer.Format("Ret_ErrNoItem", ReturnScanText.Trim());
            return;
        }

        ScanError = string.Empty;
        ReturnScanText = string.Empty;
        var existing = Lines.FirstOrDefault(line => line.VariantId == variant.VariantId);
        if (existing is not null)
        {
            existing.IncreaseCommand.Execute(null);
            return;
        }

        var row = new ReturnLineViewModel(Lines.Count + 1, variant.VariantId, variant.Name, variant.Sku, variant.Sku, variant.UnitPrice,
            SaleCart.MaxQuantity, true, FormatBase, Recalculate,
            thumbnailFile: _images.ThumbnailOfVariant(variant.VariantId), initial: _images.InitialOfVariant(variant.VariantId), hex: variant.Hex ?? _images.ColourHexOfVariant(variant.VariantId));
        row.RemoveRequested += (_, _) =>
        {
            Lines.Remove(row);
            Recalculate();
        };
        Lines.Add(row);
        Recalculate();
    }

    /// <summary>Fills the suggestions for the text typed in the exchange search box.</summary>
    public void UpdateExchangeSuggestions(string text)
    {
        var query = text.Trim();
        ExchangeSuggestions.SyncWith(query.Length == 0 ? [] : _pointOfSale.Search(query, MaxSuggestions).Select(WithPicture).ToList());
    }

    private SaleVariant WithPicture(SaleVariant variant) =>
        variant with { ThumbnailFile = _images.ThumbnailOfVariant(variant.VariantId), Initial = _images.InitialOfVariant(variant.VariantId) };

    /// <summary>Adds an exchange item the customer takes; returns false when nothing matched.</summary>
    public bool AddExchangeItem(SaleVariant variant)
    {
        ScanError = string.Empty;
        _newItems.Add(variant.VariantId, variant.Name, variant.Sku, variant.UnitPrice);
        ExchangeSuggestions.Clear();
        Recalculate();
        return true;
    }

    /// <summary>Enter in the exchange search box without choosing a suggestion: a scanned code or the best match.</summary>
    public bool AddExchangeByQuery(string text, bool exactOnly = false)
    {
        var variant = Find(text, exactOnly);
        if (variant is null)
        {
            ScanError = text.Trim().Length == 0 ? string.Empty : _localizer.Format("Ret_ErrNoItem", text.Trim());
            return false;
        }

        return AddExchangeItem(variant);
    }

    /// <summary>Step 1: opens the confirmation with the summary. Nothing is saved yet.</summary>
    [RelayCommand]
    private void Review()
    {
        if (!CanSave)
        {
            return;
        }

        var returned = SelectedLines();
        var amounts = ReturnRules.Calculate(returned, IsNoReceipt ? null : _sale?.Basis);
        var newTotal = NewItemsTotal();
        var balance = IsExchange ? ReturnRules.ExchangeBalance(amounts.Refund, newTotal) : 0m;
        var currency = SelectedCurrency ?? _settings.Rates.BaseCurrency;
        var settleBase = IsExchange ? Math.Abs(balance) : amounts.Refund;
        var rate = _settings.Rates.RateOf(currency);
        _pendingExchange = IsExchange;
        _pendingBalance = balance;
        _pendingRefund = amounts.Refund;
        _pendingRequest = new ReturnRequest(
            IsNoReceipt ? null : _sale?.Number,
            IsExchange ? ReturnType.Exchange : ReturnType.Refund,
            ReasonIndex > 0 ? (ReturnReason)(ReasonIndex - 1) : null,
            Note.Trim(),
            returned,
            IsExchange ? _newItems.Lines : [],
            amounts.Refund,
            balance,
            currency,
            _settings.Rates.FromBase(settleBase, currency),
            rate);
        DoneNumberText = string.Empty;
        ShowPending();
        ConfirmPhase = ReturnConfirmPhase.Review;
        UpdatePhase();
        IsReviewOpen = true;
    }

    /// <summary>Back from the confirmation to the form; everything entered is kept.</summary>
    [RelayCommand]
    private void CancelReview()
    {
        if (ConfirmPhase == ReturnConfirmPhase.Review)
        {
            IsReviewOpen = false;
        }
    }

    /// <summary>
    /// Esc: steps back from the confirmation to the form (true), or does nothing and lets the pop-up close (false),
    /// for example once the return is saved.
    /// </summary>
    public bool TryStepBack()
    {
        if (IsReviewOpen && ConfirmPhase == ReturnConfirmPhase.Review)
        {
            IsReviewOpen = false;
            return true;
        }

        return false;
    }

    /// <summary>What clicking the return's notification opens: its first stock movement, else the sale it came from, else nothing.</summary>
    private static NotificationTarget? ReturnTarget(ReturnRequest request, ReturnReceipt receipt) =>
        receipt.FirstMovementId.Length > 0 ? new NotificationTarget(NotificationTargetKind.Movement, receipt.FirstMovementId)
        : request.SaleNumber is { } sale ? new NotificationTarget(NotificationTargetKind.Receipt, sale)
        : null;

    /// <summary>Step 2: writes the return or exchange, shows a check, then switches the buttons to "New return" and Close.</summary>
    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (!IsReviewOpen || ConfirmPhase != ReturnConfirmPhase.Review || _isSaving || _pendingRequest is not { } request)
        {
            return;
        }

        _isSaving = true;
        try
        {
            var receipt = _service.Save(request);
            DoneNumberText = _localizer.Format("Ret_DoneNumber", receipt.ReturnNumber);
            ConfirmPhase = ReturnConfirmPhase.Saved;
            UserFeedback.Success("Toast_ReturnSaved", ReturnTarget(request, receipt), DoneNumberText);
        }
        finally
        {
            _isSaving = false;
        }

        // Hold the check so the user sees the save succeeded, then morph into the next actions.
        await Task.Delay(700);
        if (ConfirmPhase != ReturnConfirmPhase.Saved)
        {
            return;
        }

        ConfirmPhase = ReturnConfirmPhase.Done;
    }

    /// <summary>Leaves the confirmation and starts a fresh return; the pop-up stays open.</summary>
    [RelayCommand]
    private void NewReturn() => Reset();

    /// <summary>Closes the confirmation and the pop-up.</summary>
    [RelayCommand]
    private void Done() => CloseRequested?.Invoke(this, EventArgs.Empty);

    partial void OnConfirmPhaseChanged(ReturnConfirmPhase value) => UpdatePhase();

    partial void OnDoneNumberTextChanged(string value) => OnPropertyChanged(nameof(HasDoneNumber));

    partial void OnHasSaleChanged(bool value)
    {
        OnPropertyChanged(nameof(HasItemsSource));
        OnPropertyChanged(nameof(IsNoSaleYet));
    }

    partial void OnIsNoReceiptChanged(bool value)
    {
        OnPropertyChanged(nameof(HasItemsSource));
        OnPropertyChanged(nameof(IsNoSaleYet));
        OnPropertyChanged(nameof(IsNoReceiptEmpty));
    }

    partial void OnLookupErrorChanged(string value) => OnPropertyChanged(nameof(HasLookupError));

    partial void OnScanErrorChanged(string value) => OnPropertyChanged(nameof(HasScanError));

    partial void OnCappedNoteChanged(string value) => OnPropertyChanged(nameof(HasCappedNote));

    partial void OnSettleTextChanged(string value) => OnPropertyChanged(nameof(ShowSettle));

    partial void OnIsExchangeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRefund));
        Recalculate();
    }

    partial void OnSelectedCurrencyChanged(string? value)
    {
        foreach (var chip in Currencies)
        {
            chip.IsSelected = string.Equals(chip.Code, value, StringComparison.OrdinalIgnoreCase);
        }

        if (!_isResetting)
        {
            Recalculate();
        }
    }

    /// <summary>The "Returned" pill of lines that earlier returns took back, fully or in part.</summary>
    private void RefreshLineStatus()
    {
        foreach (var line in Lines)
        {
            line.SetStatus(line.ReturnedQuantity == 0
                ? string.Empty
                : line.CanReturn ? _localizer.Format("Ret_ReturnedSome", line.ReturnedQuantity) : _localizer["Ret_Returned"]);
        }
    }

    private void RebuildCurrencies()
    {
        Currencies.Clear();
        foreach (var code in _settings.Currencies)
        {
            Currencies.Add(new CurrencyChipViewModel(code, CurrencyFormat.ChipLabel(code),
                string.Equals(code, SelectedCurrency, StringComparison.OrdinalIgnoreCase), chosen => SelectedCurrency = chosen));
        }
    }

    private SaleVariant? Find(string text, bool exactOnly = false)
    {
        var query = text.Trim();
        return query.Length == 0 ? null : _pointOfSale.FindByCode(query) ?? (exactOnly ? null : _pointOfSale.Search(query, 1).FirstOrDefault());
    }

    private List<ReturnedLine> SelectedLines() => Lines
        .Where(line => line.IsSelected && line.Quantity > 0)
        .Select(line => new ReturnedLine(line.VariantId, line.Name, line.Sku, line.UnitPrice, line.Quantity))
        .ToList();

    /// <summary>The new items with the store's current tax; an exchange has no discount.</summary>
    private decimal NewItemsTotal() =>
        SaleTotals.Calculate(_newItems.Subtotal, 0m, _settings.TaxRate, _settings.TaxMode).Total;

    private void SetNewItem(string variantId, int quantity)
    {
        _newItems.SetQuantity(variantId, quantity);
        Recalculate();
    }

    /// <summary>Redraws every number and the primary button after any change to the ticks, quantities, type or currency.</summary>
    private void Recalculate()
    {
        var returned = SelectedLines();
        var amounts = ReturnRules.Calculate(returned, IsNoReceipt ? null : _sale?.Basis);
        var count = returned.Sum(line => line.Quantity);
        var currency = SelectedCurrency ?? _settings.Rates.BaseCurrency;
        var newTotal = NewItemsTotal();
        var balance = ReturnRules.ExchangeBalance(amounts.Refund, newTotal);

        ItemsTitle = _localizer[IsExchange ? "Ret_ItemsTitleExchange" : "Ret_ItemsTitle"];
        if (IsExchange)
        {
            Kpi1Label = _localizer["Ret_KpiCredit"];
            Kpi1Text = FormatBase(amounts.Refund);
            Kpi2Label = _localizer["Ret_KpiNewItems"];
            Kpi2Text = FormatBase(newTotal);
        }
        else
        {
            Kpi1Label = _localizer["Ret_KpiItems"];
            Kpi1Text = count.ToString(CultureInfo.InvariantCulture);
            Kpi2Label = _localizer["Ret_KpiSubtotal"];
            Kpi2Text = FormatBase(amounts.Value);
        }
        CappedNote = amounts.IsCapped ? _localizer["Ret_Capped"] : string.Empty;
        (AmountLabel, AmountText) = AmountParts(IsExchange, balance, amounts.Refund, null);

        var settleBase = IsExchange ? Math.Abs(balance) : amounts.Refund;
        var isBase = string.Equals(currency, _settings.Rates.BaseCurrency, StringComparison.OrdinalIgnoreCase);
        SettleText = isBase || settleBase == 0m ? string.Empty : FormatIn(settleBase, currency);

        PrimaryText = _localizer[IsExchange ? "Ret_PrimaryExchange" : "Ret_PrimaryRefund"];
        CanSave = count > 0 && (!IsExchange || !_newItems.IsEmpty);

        RefreshExchangeLines();
        OnPropertyChanged(nameof(HasLines));
        OnPropertyChanged(nameof(IsNoReceiptEmpty));
    }

    private void RefreshExchangeLines()
    {
        ExchangeLines.Clear();
        foreach (var line in _newItems.Lines)
        {
            ExchangeLines.Add(new ExchangeLineViewModel(ExchangeLines.Count + 1, line.VariantId, line.Name, line.Sku, line.Quantity, FormatBase(line.LineTotal), SetNewItem,
                _images.ThumbnailOfVariant(line.VariantId), _images.InitialOfVariant(line.VariantId), _images.ColourHexOfVariant(line.VariantId)));
        }

        OnPropertyChanged(nameof(HasExchangeLines));
    }

    /// <summary>The label and amount of the summary's highlighted row, in the base currency or the settle currency.</summary>
    private (string Label, string Text) AmountParts(bool exchange, decimal balance, decimal refund, string? currency)
    {
        string Format(decimal baseAmount) => currency is null || string.Equals(currency, _settings.Rates.BaseCurrency, StringComparison.OrdinalIgnoreCase)
            ? FormatBase(baseAmount)
            : FormatIn(baseAmount, currency);

        if (!exchange)
        {
            return (_localizer["Ret_RefundAmount"], Format(refund));
        }

        var label = balance > 0m ? "Ret_BalancePays" : balance < 0m ? "Ret_BalanceReceives" : "Ret_BalanceEven";
        return (_localizer[label], Format(Math.Abs(balance)));
    }

    private AddedItemViewModel DoneRow(string name, string sku, decimal price, int quantity, int index) => new(
        name, string.Empty, sku, FormatBase(price), quantity.ToString(CultureInfo.InvariantCulture), FormatBase(Money.Round(price * quantity)), index % 2 == 1);

    private void RefreshText()
    {
        foreach (var line in Lines)
        {
            line.Refresh();
        }

        RefreshLineStatus();

        Recalculate();
        UpdatePhase();
        if (IsReviewOpen && ConfirmPhase == ReturnConfirmPhase.Review)
        {
            ShowPending();
        }
    }

    private void UpdatePhase()
    {
        OnPropertyChanged(nameof(IsReviewing));
        OnPropertyChanged(nameof(IsSavedCheck));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsSaved));
        var exchange = _pendingExchange;
        ReviewTitle = _localizer[IsReviewing
            ? exchange ? "Ret_ReviewTitleExchange" : "Ret_ReviewTitleRefund"
            : "Ret_DoneTitle"];
        DoneSubtitle = _localizer[IsReviewing
            ? exchange ? "Ret_ReviewSubtitleExchange" : "Ret_ReviewSubtitleRefund"
            : exchange ? "Ret_DoneSubtitleExchange" : "Ret_DoneSubtitleRefund"];
    }

    /// <summary>Fills the confirmation tables and the amount from the pending return (the same figures that are written on Confirm).</summary>
    private void ShowPending()
    {
        if (_pendingRequest is not { } request)
        {
            return;
        }

        DoneReturned.Clear();
        foreach (var line in request.Returned)
        {
            DoneReturned.Add(DoneRow(line.Name, line.Sku, line.UnitPrice, line.Quantity, DoneReturned.Count));
        }

        DoneTaken.Clear();
        foreach (var line in request.NewItems)
        {
            DoneTaken.Add(DoneRow(line.Name, line.Sku, line.UnitPrice, line.Quantity, DoneTaken.Count));
        }

        (DoneAmountLabel, DoneAmountText) = AmountParts(_pendingExchange, _pendingBalance, _pendingRefund, request.SettleCurrency);
        OnPropertyChanged(nameof(ShowDoneTaken));
        UpdatePhase();
    }

    private string FormatBase(decimal amount) => CurrencyFormat.Amount(amount, _settings.Rates.BaseCurrency, _localizer.Culture);

    private string FormatIn(decimal baseAmount, string currency) =>
        CurrencyFormat.Amount(_settings.Rates.FromBase(baseAmount, currency), currency, _localizer.Culture);
}

/// <summary>One row of the Returns receipt search dropdown.</summary>
public sealed record ReceiptSuggestion(string Number, string Title, string Subtitle);

/// <summary>Stages of the Returns confirmation buttons.</summary>
public enum ReturnConfirmPhase
{
    /// <summary>Summary shown; Confirm and Cancel.</summary>
    Review,

    /// <summary>Return saved; the Confirm button shows a check.</summary>
    Saved,

    /// <summary>"New return" and Close.</summary>
    Done,
}
