using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Receipts;
using Estoq.Core.Sales;
using Estoq.Core.Setup;

namespace Estoq.App.ViewModels.PointOfSale;

/// <summary>
/// State of the F1 point of sale pop-up (docs/features/point-of-sale.md). A singleton, so the cart survives a
/// language change or an accidental close. Money rules live in <c>Estoq.Core.Sales</c>; this class only wires them to the screen.
/// </summary>
public sealed partial class PointOfSaleViewModel : ObservableObject
{
    private const int MaxSuggestions = 6;

    private readonly IPointOfSaleService _service;
    private readonly IProductImages _images;
    private readonly ISaleReceiptPrinter _printer;
    private readonly ISaleReceiptRenderer _renderer;
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;
    private readonly SaleCart _cart = new();
    private readonly Dictionary<string, int> _onHand = [];
    private readonly Dictionary<string, string?> _colourHex = [];
    private readonly Dictionary<string, string> _barcodes = [];
    private readonly List<PaymentLine> _payments = [];

    private SaleSettings _settings;
    private bool _wasPointOfSaleOpen;
    private decimal _discountPercent;
    private PaymentMethod _method = PaymentMethod.Cash;
    private string _currency;
    private ReceiptData? _savedReceipt;

    public PointOfSaleViewModel(
        IPointOfSaleService service,
        ISaleReceiptPrinter printer,
        ISaleReceiptRenderer renderer,
        ISessionService session,
        ILocalizer localizer,
        IPopupService popups,
        IProductImages images)
    {
        _images = images;
        _service = service;
        _printer = printer;
        _renderer = renderer;
        _session = session;
        _localizer = localizer;
        _settings = service.GetSettings();
        _currency = _settings.Rates.BaseCurrency;
        _wasPointOfSaleOpen = popups.Current == PopupKind.PointOfSale;
        BuildChoices();
        Recalculate();

        _localizer.LanguageChanged += (_, _) =>
        {
            BuildChoices();
            Recalculate();
        };
        popups.Changed += OnPopupChanged;
    }

    public ObservableCollection<CartLineViewModel> Lines { get; } = [];

    public ObservableCollection<SaleVariant> Suggestions { get; } = [];

    public ObservableCollection<CurrencyChipViewModel> Currencies { get; } = [];

    public ObservableCollection<PaymentMethodViewModel> Methods { get; } = [];

    public ObservableCollection<PaymentLineViewModel> PaymentLines { get; } = [];

    public ObservableCollection<CartLineViewModel> CompletedSaleLines { get; } = [];

    public ObservableCollection<PaymentLineViewModel> CompletedPaymentLines { get; } = [];

    public ObservableCollection<DiscountPresetViewModel> DiscountPresets { get; } = [];

    [ObservableProperty]
    public partial double DiscountFlyoutWidth { get; set; } = 224;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ScanMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DiscountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ApprovalCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DiscountError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool NeedsApproval { get; set; }

    [ObservableProperty]
    public partial bool IsCartEmpty { get; set; } = true;

    [ObservableProperty]
    public partial bool HasDiscount { get; set; }

    /// <summary>False when no discount is switched on for the signed-in role in Settings: the Add discount button is disabled.</summary>
    [ObservableProperty]
    public partial bool DiscountsEnabled { get; set; } = true;

    /// <summary>Tooltip of the Add discount button; explains why it is off, empty otherwise.</summary>
    [ObservableProperty]
    public partial string DiscountsOffTip { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasPaymentLines { get; set; }

    [ObservableProperty]
    public partial bool CanAddPayment { get; set; }

    [ObservableProperty]
    public partial bool NeedsCashForChange { get; set; }

    [ObservableProperty]
    public partial bool HasAmountToReturn { get; set; }

    [ObservableProperty]
    public partial bool HasRemainingToPay { get; set; }

    [ObservableProperty]
    public partial bool CanComplete { get; set; }

    /// <summary>True while the confirmation pop-up covers the sale (before and after the sale is saved).</summary>
    [ObservableProperty]
    public partial bool IsReviewOpen { get; set; }

    /// <summary>Where the confirmation buttons are: Confirm and Cancel, the saved check, then Reprint receipt, New sale and Close.</summary>
    [ObservableProperty]
    public partial SaleConfirmPhase ConfirmPhase { get; set; } = SaleConfirmPhase.Review;

    /// <summary>Turns true a moment after the final buttons appear, so they fade in instead of popping.</summary>
    [ObservableProperty]
    public partial bool ActionsReady { get; set; }

    [ObservableProperty]
    public partial string ReviewTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReviewSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ItemsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PriceHeader { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalHeader { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubtotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DiscountTotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TaxLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TaxInfo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TaxText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RemainingToPayText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DiscountHint { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneNumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneTotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DonePaidText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneTaxLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneTaxText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneChangeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DoneHasChange { get; set; }

    public bool HasSuggestions => Suggestions.Count > 0;

    public bool HasScanMessage => ScanMessage.Length > 0;

    public bool HasDiscountError => DiscountError.Length > 0;

    public string CurrentCurrencySymbol => CurrencyFormat.Symbol(_currency);

    public string AmountDecimalSeparator => _localizer.Culture.NumberFormat.NumberDecimalSeparator;

    public bool IsReviewing => ConfirmPhase == SaleConfirmPhase.Review;

    public bool IsSavedCheck => ConfirmPhase == SaleConfirmPhase.Saved;

    public bool IsDone => ConfirmPhase == SaleConfirmPhase.Done;

    /// <summary>True once the sale is saved (check shown or final buttons shown).</summary>
    public bool IsSaved => ConfirmPhase != SaleConfirmPhase.Review;

    private void OnPopupChanged(object? sender, EventArgs e)
    {
        var isPointOfSaleOpen = sender is IPopupService popups && popups.Current == PopupKind.PointOfSale;
        if (isPointOfSaleOpen && !IsReviewOpen)
        {
            Reload();
        }
        else if (!isPointOfSaleOpen && _wasPointOfSaleOpen)
        {
            ResetSale();
            CloseReview();
            Recalculate();
        }

        _wasPointOfSaleOpen = isPointOfSaleOpen;
    }

    /// <summary>The picture (or first letter) shown beside a search result, as in the inventory table.</summary>
    private SaleVariant WithPicture(SaleVariant variant) =>
        variant with { ThumbnailFile = _images.ThumbnailOfVariant(variant.VariantId), Initial = _images.InitialOfVariant(variant.VariantId) };

    partial void OnSearchTextChanged(string value)
    {
        ScanMessage = string.Empty;
        Suggestions.SyncWith(value.Trim().Length >= 2 ? _service.Search(value, MaxSuggestions).Select(WithPicture).ToList() : []);

        OnPropertyChanged(nameof(HasSuggestions));
    }

    partial void OnScanMessageChanged(string value) => OnPropertyChanged(nameof(HasScanMessage));

    partial void OnDiscountErrorChanged(string value) => OnPropertyChanged(nameof(HasDiscountError));

    partial void OnConfirmPhaseChanged(SaleConfirmPhase value)
    {
        OnPropertyChanged(nameof(IsReviewing));
        OnPropertyChanged(nameof(IsSavedCheck));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsSaved));
        ReviewTitle = _localizer[value == SaleConfirmPhase.Review ? "Pos_ConfirmTitle" : "Pos_DoneTitle"];
        ReviewSubtitle = value == SaleConfirmPhase.Review ? ItemsText : DoneNumberText;
    }

    partial void OnAmountTextChanged(string value) => CanAddPayment = TryGetEntry(out var amount) && amount > 0m;

    partial void OnDiscountTextChanged(string value)
    {
        DiscountError = string.Empty;
        NeedsApproval = false;
    }

    /// <summary>Enter in the scan field: an exact barcode or SKU adds the item, otherwise the single or first match does.</summary>
    [RelayCommand]
    private void Scan() => Scan(false);

    /// <summary>A scanned barcode (<paramref name="exactOnly"/>) adds only an exact barcode or SKU match; typed text may take the best match.</summary>
    public void Scan(bool exactOnly)
    {
        var text = SearchText.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var variant = _service.FindByCode(text)
            ?? (exactOnly ? null : Suggestions.Count > 0 ? Suggestions[0] : _service.Search(text, 1).FirstOrDefault());
        if (variant is null)
        {
            ScanMessage = _localizer.Format("Pos_NoMatch", text);
            return;
        }

        AddVariant(variant);
    }

    /// <summary>Adds a variant chosen from the suggestion list.</summary>
    public void AddVariant(SaleVariant variant)
    {
        _onHand[variant.VariantId] = variant.OnHand;
        _colourHex[variant.VariantId] = variant.Hex;
        _barcodes[variant.VariantId] = variant.Barcode;
        _cart.Add(variant.VariantId, variant.Name, variant.Sku, variant.UnitPrice);
        SearchText = string.Empty;
        Recalculate();
    }

    public void SetQuantity(string variantId, int quantity)
    {
        _cart.SetQuantity(variantId, quantity);
        Recalculate();
    }

    private void SelectCurrency(string code)
    {
        _currency = code;
        foreach (var chip in Currencies)
        {
            chip.IsSelected = chip.Code == code;
        }

        Recalculate();
    }

    public void SelectMethod(PaymentMethod method)
    {
        _method = method;
        AmountText = string.Empty;
        foreach (var tile in Methods)
        {
            tile.IsSelected = tile.Method == method;
        }
    }

    /// <summary>Applies the typed discount when the role allows it, or when a manager approval code is given.</summary>
    public bool TryApplyDiscount()
    {
        if (string.IsNullOrWhiteSpace(DiscountText))
        {
            RemoveDiscount();
            return true;
        }

        if (!TryParsePercent(DiscountText, out var percent))
        {
            DiscountError = _localizer["Pos_DiscountInvalid"];
            return false;
        }

        switch (DiscountPolicy.Evaluate(_service.CurrentRole, percent, _settings.Discounts))
        {
            case DiscountDecision.Disabled:
                DiscountError = _localizer["Pos_DiscountsOff"];
                return false;
            case DiscountDecision.Invalid:
                DiscountError = _localizer["Pos_DiscountInvalid"];
                return false;
            case DiscountDecision.NotOffered:
                DiscountError = _localizer["Pos_DiscountNotOffered"];
                return false;
        }

        _discountPercent = percent;
        ApprovalCode = string.Empty;
        Recalculate();
        return true;
    }

    /// <summary>Applies one of the discounts offered to the signed-in role (Settings > Discounts).</summary>
    public bool TryApplyDiscountPreset(decimal percent)
    {
        DiscountText = percent.ToString("0.##", _localizer.Culture);
        return TryApplyDiscount();
    }

    [RelayCommand]
    private void RemoveDiscount()
    {
        _discountPercent = 0m;
        DiscountText = string.Empty;
        ApprovalCode = string.Empty;
        Recalculate();
    }

    /// <summary>Opens the discount flyout with the current value.</summary>
    public void PrepareDiscountEditor()
    {
        RefreshDiscountPresets();
        DiscountText = string.Empty;
        ApprovalCode = string.Empty;
        DiscountError = string.Empty;
    }

    public bool AddPayment(PaymentMethod method)
    {
        if (!TryGetEntry(out var amount) || amount <= 0m)
        {
            return false;
        }

        _method = method;
        foreach (var tile in Methods)
        {
            tile.IsSelected = tile.Method == method;
        }

        // Same method and currency: add to the existing row instead of listing the method twice.
        var existing = _payments.FindIndex(payment => payment.Method == method && payment.Currency == _currency);
        if (existing >= 0)
        {
            _payments[existing] = _payments[existing] with { Amount = _payments[existing].Amount + amount };
        }
        else
        {
            _payments.Add(new PaymentLine(method, _currency, amount));
        }

        AmountText = string.Empty;
        Recalculate();
        return true;
    }

    /// <summary>Complete sale button: opens the confirmation pop-up with the summary. Nothing is saved yet.</summary>
    [RelayCommand]
    private void Complete()
    {
        if (!CanComplete || IsReviewOpen)
        {
            return;
        }

        var totals = CurrentTotals();
        var payments = AllPayments();

        CompletedSaleLines.Clear();
        var number = 0;
        foreach (var line in _cart.Lines)
        {
            number++;
            CompletedSaleLines.Add(new CartLineViewModel(
                number, line.VariantId, line.Name, line.Sku, line.Quantity,
                CurrencyFormat.Amount(_settings.Rates.FromBase(line.UnitPrice, _currency), _currency, _localizer.Culture),
                Show(line.LineTotal), null, static (_, _) => { }, _images.ThumbnailOfVariant(line.VariantId), _images.InitialOfVariant(line.VariantId)));
        }

        CompletedPaymentLines.Clear();
        foreach (var payment in payments)
        {
            CompletedPaymentLines.Add(new PaymentLineViewModel(
                _localizer[$"Pos_Method_{payment.Method}"],
                CurrencyFormat.Amount(payment.Amount, payment.Currency, _localizer.Culture),
                false,
                static () => { }));
        }

        var settlement = PaymentSettlement.Calculate(totals.Total, payments, _settings.Rates);
        _savedReceipt = null;
        DoneNumberText = string.Empty;
        DoneTotalText = Show(totals.Total);
        DonePaidText = Show(settlement.Paid);
        DoneTaxLabel = TaxLabel;
        DoneTaxText = Show(totals.Tax);
        DoneHasChange = settlement.Change > 0m;
        DoneChangeText = Show(settlement.Change);
        ActionsReady = false;
        ConfirmPhase = SaleConfirmPhase.Review;
        OnConfirmPhaseChanged(ConfirmPhase);
        IsReviewOpen = true;
    }

    /// <summary>Back from the confirmation to the sale; the cart, discount and payments are kept.</summary>
    [RelayCommand]
    private void CancelReview()
    {
        if (ConfirmPhase == SaleConfirmPhase.Review)
        {
            IsReviewOpen = false;
        }
    }

    /// <summary>
    /// Confirm: saves the sale, prints the receipt automatically, shows a check, then switches to Reprint receipt,
    /// New sale and Close.
    /// </summary>
    [RelayCommand]
    private async Task ConfirmSaleAsync()
    {
        if (!IsReviewOpen || ConfirmPhase != SaleConfirmPhase.Review || !CanComplete)
        {
            return;
        }

        var totals = CurrentTotals();
        var request = new SaleRequest(_cart.Lines.ToList(), _discountPercent, totals, AllPayments(), _settings.Rates);
        var receipt = _service.Complete(request);

        _savedReceipt = _renderer.Compose(receipt.SaleNumber, DateTime.Now, _session.UserName ?? string.Empty, request, receipt.Change, isReprint: false);
        DoneNumberText = _localizer.Format("Pos_DoneNumber", receipt.SaleNumber);
        DoneTotalText = Show(receipt.Totals.Total);
        DoneHasChange = receipt.Change > 0m;
        DoneChangeText = Show(receipt.Change);
        ConfirmPhase = SaleConfirmPhase.Saved;
        OnConfirmPhaseChanged(ConfirmPhase);
        UserFeedback.Success("Toast_SaleCompleted", new NotificationTarget(NotificationTargetKind.Receipt, receipt.SaleNumber), DoneNumberText);

        await PrintReceiptAsync();

        // Hold the check so the cashier sees the save succeeded, then morph into the next actions.
        await Task.Delay(700);
        if (ConfirmPhase != SaleConfirmPhase.Saved)
        {
            return;
        }

        ConfirmPhase = SaleConfirmPhase.Done;
        OnConfirmPhaseChanged(ConfirmPhase);
        await Task.Delay(20);
        ActionsReady = ConfirmPhase == SaleConfirmPhase.Done;
    }

    /// <summary>Reprint receipt, for when the first print failed. Same hook as the automatic print.</summary>
    [RelayCommand]
    private Task ReprintReceiptAsync() => IsSaved ? PrintReceiptAsync(reprint: true) : Task.CompletedTask;

    private async Task PrintReceiptAsync(bool reprint = false)
    {
        try
        {
            if (_savedReceipt is { } saved)
            {
                await _printer.PrintAsync(saved with { IsReprint = reprint });
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // A printer fault must never undo a saved sale; the cashier can use Reprint receipt.
        }
    }

    /// <summary>Starts the next sale: everything cleared, the selected currency and method kept.</summary>
    [RelayCommand]
    private void NewSale()
    {
        ResetSale();
        CloseReview();
        Reload();
    }

    private void CloseReview()
    {
        IsReviewOpen = false;
        ActionsReady = false;
        _savedReceipt = null;
        DoneNumberText = string.Empty;
        ConfirmPhase = SaleConfirmPhase.Review;
    }

    private void Reload()
    {
        _settings = _service.GetSettings();
        if (!_settings.Currencies.Contains(_currency))
        {
            _currency = _settings.Rates.BaseCurrency;
        }

        BuildChoices();
        Recalculate();
    }

    private void ResetSale()
    {
        _cart.Clear();
        _onHand.Clear();
        _colourHex.Clear();
        _barcodes.Clear();
        _payments.Clear();
        _discountPercent = 0m;
        SearchText = string.Empty;
        ScanMessage = string.Empty;
        AmountText = string.Empty;
        DiscountText = string.Empty;
        ApprovalCode = string.Empty;
    }

    private void BuildChoices()
    {
        Currencies.Clear();
        foreach (var code in _settings.Currencies)
        {
            Currencies.Add(new CurrencyChipViewModel(code, CurrencyFormat.ChipLabel(code), code == _currency, SelectCurrency));
        }

        Methods.Clear();
        var usage = _service.GetPaymentMethodUsage();
        foreach (var method in PaymentMethods.All.OrderByDescending(method => usage.GetValueOrDefault(method)))
        {
            Methods.Add(new PaymentMethodViewModel(method, _localizer[$"Pos_Method_{method}"], method == _method));
        }

        RefreshDiscountPresets();
    }

    private void RefreshDiscountPresets()
    {
        var presets = _settings.Discounts.PercentsFor(_service.CurrentRole);
        const double buttonMinWidth = 54;
        const double spacing = 8;
        const double horizontalPadding = 34; // 32 px inner padding plus the 1 px border on each side.
        DiscountFlyoutWidth = Math.Max(224, presets.Count * buttonMinWidth
            + Math.Max(0, presets.Count - 1) * spacing + horizontalPadding);
        var buttonWidth = presets.Count == 0
            ? 0
            : (DiscountFlyoutWidth - horizontalPadding - Math.Max(0, presets.Count - 1) * spacing) / presets.Count;

        DiscountPresets.Clear();
        foreach (var preset in presets)
        {
            DiscountPresets.Add(new DiscountPresetViewModel(preset, buttonWidth, _localizer.Culture));
        }
    }

    private SaleTotals CurrentTotals() =>
        SaleTotals.Calculate(_cart.Subtotal, _discountPercent, _settings.TaxRate, _settings.TaxMode);

    private bool TryGetEntry(out decimal amount)
    {
        if (string.IsNullOrWhiteSpace(AmountText))
        {
            amount = 0m;
            return true;
        }

        return CurrencyFormat.TryParseAmount(AmountText, _localizer.Culture, out amount);
    }

    private List<PaymentLine> AllPayments() => [.. _payments];

    private string Show(decimal baseAmount) =>
        CurrencyFormat.Amount(_settings.Rates.FromBase(baseAmount, _currency), _currency, _localizer.Culture);

    private bool TryParsePercent(string? text, out decimal percent)
    {
        percent = 0m;
        var trimmed = text?.Trim().TrimEnd('%').Trim();
        return !string.IsNullOrEmpty(trimmed)
            && decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, _localizer.Culture, out percent);
    }

    /// <summary>Recomputes every figure and row from the cart, discount, payments and the amount being typed.</summary>
    private void Recalculate()
    {
        var rates = _settings.Rates;
        var totals = CurrentTotals();
        var settlement = PaymentSettlement.Calculate(totals.Total, _payments, rates);

        Lines.Clear();
        var number = 0;
        foreach (var line in _cart.Lines)
        {
            number++;
            var onHand = _onHand.GetValueOrDefault(line.VariantId);
            Lines.Add(new CartLineViewModel(
                number,
                line.VariantId,
                line.Name,
                line.Sku,
                line.Quantity,
                CurrencyFormat.Amount(rates.FromBase(line.UnitPrice, _currency), _currency, _localizer.Culture),
                Show(line.LineTotal),
                StockNote(onHand, line.Quantity),
                SetQuantity,
                _images.ThumbnailOfVariant(line.VariantId),
                _images.InitialOfVariant(line.VariantId),
                _colourHex.GetValueOrDefault(line.VariantId),
                _barcodes.GetValueOrDefault(line.VariantId)));
        }

        PaymentLines.Clear();
        for (var i = 0; i < _payments.Count; i++)
        {
            var index = i;
            var payment = _payments[i];
            PaymentLines.Add(new PaymentLineViewModel(
                _localizer[$"Pos_Method_{payment.Method}"],
                CurrencyFormat.Amount(payment.Amount, payment.Currency, _localizer.Culture),
                i % 2 == 1,
                () =>
                {
                    _payments.RemoveAt(index);
                    Recalculate();
                }));
        }

        IsCartEmpty = _cart.IsEmpty;
        HasDiscount = _discountPercent > 0m;
        HasPaymentLines = _payments.Count > 0;
        HasAmountToReturn = settlement.Change > 0m;
        HasRemainingToPay = HasPaymentLines && settlement.Remaining > 0m;
        ItemsText = _cart.ItemCount == 1 ? _localizer["Pos_ItemOne"] : _localizer.Format("Pos_Items", _cart.ItemCount);
        PriceHeader = _localizer.Format("Pos_ColPrice", _currency);
        TotalHeader = _localizer.Format("Pos_ColTotal", _currency);
        SubtotalText = Show(totals.Subtotal);
        DiscountTotalText = HasDiscount
            ? $"- {Show(totals.Discount)} ({_discountPercent.ToString("0.##", _localizer.Culture)} %)"
            : Show(0m);
        TaxLabel = _localizer.Format("Pos_Tax", _settings.TaxRate.Percent.ToString("0.##", _localizer.Culture));
        TaxInfo = _localizer[_settings.TaxMode == TaxMode.Included ? "Pos_TaxIncludedInfo" : "Pos_TaxExcludedInfo"];
        TaxText = Show(totals.Tax);
        TotalText = Show(totals.Total);
        DiscountHint = _localizer["Pos_DiscountHint"];
        DiscountsEnabled = _settings.Discounts.PercentsFor(_service.CurrentRole).Count > 0;
        DiscountsOffTip = DiscountsEnabled ? string.Empty : _localizer["Pos_DiscountsOff"];

        BalanceText = Show(settlement.Change);
        RemainingToPayText = Show(settlement.Remaining);
        NeedsCashForChange = HasAmountToReturn;

        CanComplete = !_cart.IsEmpty && settlement.IsCovered;
    }

    private string? StockNote(int onHand, int quantity) => StockCheck.Evaluate(onHand, quantity) switch
    {
        StockLevel.OutOfStock => _localizer["Pos_StockOut"],
        StockLevel.Partial => _localizer.Format("Pos_StockPartial", onHand),
        _ => null,
    };
}

/// <summary>Stages of the sale confirmation pop-up buttons.</summary>
public enum SaleConfirmPhase
{
    /// <summary>Summary shown; Confirm sale and Cancel.</summary>
    Review,

    /// <summary>Sale saved; the Confirm button shows a check.</summary>
    Saved,

    /// <summary>Reprint receipt, New sale and Close.</summary>
    Done,
}
