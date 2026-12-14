using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.App.ViewModels.AddProduct;
using Estoq.App.ViewModels.Returns;
using Estoq.App.ViewModels.Settings;
using Estoq.App.ViewModels.StockAdjustments;
using Estoq.Core.Feedback;

namespace Estoq.App.ViewModels;

/// <summary>
/// Drives the shared pop-up shown by F1 to F4. The text for each flow lives here until the flow is built;
/// each roadmap step replaces the placeholder message with the real flow content.
/// </summary>
public sealed partial class PopupViewModel : ObservableObject, IScreenReset
{
    private readonly IPopupService _popups;
    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;
    private readonly AddProductViewModel _addProduct;
    private readonly ReturnsViewModel _returns;
    private readonly StockAdjustmentViewModel _adjustment;
    private readonly SettingsViewModel _settingsForm;
    private readonly PointOfSale.PointOfSaleViewModel _pointOfSale;
    private readonly LoadingGate _primaryGate;
    private PopupKind? _shown;
    private IReadOnlyList<string>? _pendingAdjustSkus;
    private Action? _pendingOpen;

    public PopupViewModel(IPopupService popups, ILocalizer localizer, ISessionService session, AddProductViewModel addProduct, ReturnsViewModel returns, StockAdjustmentViewModel adjustment, SettingsViewModel settings, IFeedbackService feedback, PointOfSale.PointOfSaleViewModel pointOfSale)
    {
        _pointOfSale = pointOfSale;
        _popups = popups;
        _localizer = localizer;
        _session = session;
        _addProduct = addProduct;
        _returns = returns;
        _adjustment = adjustment;
        _settingsForm = settings;

        // The primary button shows its own spinner and "Saving..." when its action runs longer than the loading delay (ui-implementation.md, "Loading states").
        _primaryGate = feedback.CreateGate();
        _primaryGate.Changed += (_, _) => IsPrimaryBusy = _primaryGate.IsVisible;
        _popups.Changed += (_, _) => Refresh();
        _localizer.LanguageChanged += (_, _) => Refresh();

        // The Add product form decides when its primary action is allowed; saving closes the pop-up.
        _addProduct.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AddProductViewModel.Name) && _popups.Current == PopupKind.AddItems)
            {
                Title = AddProductTitle();
            }
            if (e.PropertyName == nameof(AddProductViewModel.IsReceiving) && _popups.Current == PopupKind.AddItems)
            {
                // "Open existing item" turned the form into adding stock to that item.
                Title = AddProductTitle();
                Subtitle = Text("Items", _addProduct.IsReceiving ? "ReceiveSubtitle" : _addProduct.IsEditing ? "EditSubtitle" : "Subtitle");
                PrimaryText = Text("Items", _addProduct.IsReceiving ? "ReceivePrimary" : _addProduct.IsEditing ? "EditPrimary" : "Primary");
            }
            if (e.PropertyName is nameof(AddProductViewModel.CanSave) or nameof(AddProductViewModel.IsReviewOpen) && _popups.Current == PopupKind.AddItems)
            {
                // The form's primary action stays off while the confirmation is showing.
                IsPrimaryEnabled = _addProduct.CanSave && !_addProduct.IsReviewOpen;
            }
        };
        _addProduct.CloseRequested += (_, _) => _popups.Close();
        _addProduct.AdjustStockRequested += (_, skus) => RequestAdjustStock(skus);

        // The Returns form decides when its primary action is allowed and what it says (Refund or Exchange).
        _returns.PropertyChanged += (_, e) =>
        {
            if (_popups.Current != PopupKind.Returns)
            {
                return;
            }

            if (e.PropertyName == nameof(ReturnsViewModel.PrimaryText))
            {
                PrimaryText = _returns.PrimaryText;
            }

            if (e.PropertyName is nameof(ReturnsViewModel.CanSave) or nameof(ReturnsViewModel.IsReviewOpen))
            {
                // The form's primary action stays off while the confirmation is showing.
                IsPrimaryEnabled = _returns.CanSave && !_returns.IsReviewOpen;
            }
        };
        _returns.CloseRequested += (_, _) => _popups.Close();

        // Same for stock adjustments: the form decides when Apply is allowed, and the confirmation hides it.
        _adjustment.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(StockAdjustmentViewModel.CanApply) or nameof(StockAdjustmentViewModel.IsReviewOpen) && _popups.Current == PopupKind.StockAdjustments)
            {
                IsPrimaryEnabled = _adjustment.CanApply && !_adjustment.IsReviewOpen;
            }
        };
        _adjustment.CloseRequested += (_, _) => _popups.Close();

        // Settings: Save changes is on only while there are unsaved edits. A save keeps the pop-up open and the button shows "Saved".
        _settingsForm.PropertyChanged += (_, e) =>
        {
            if (_popups.Current != PopupKind.Settings)
            {
                return;
            }

            if (e.PropertyName == nameof(SettingsViewModel.CanSave))
            {
                IsPrimaryEnabled = _settingsForm.CanSave;
                IsPrimarySaved = _settingsForm.IsSaved;
            }

            if (e.PropertyName == nameof(SettingsViewModel.IsSaved))
            {
                IsPrimarySaved = _settingsForm.IsSaved;
            }
        };
    }

    /// <summary>The Add product form; the shell binds its "Product added" confirmation over the whole pop-up.</summary>
    public AddProductViewModel AddProduct => _addProduct;

    /// <summary>The Returns form; the shell binds its confirmation over the whole pop-up.</summary>
    public ReturnsViewModel Returns => _returns;

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Subtitle { get; set; } = string.Empty;

    /// <summary>Material glyph shown in the header badge.</summary>
    [ObservableProperty]
    public partial string Glyph { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>True while the point of sale is open. It has its own layout and does not use the shared frame.</summary>
    [ObservableProperty]
    public partial bool IsPointOfSale { get; set; }

    /// <summary>True while a pop-up that still uses the shared frame is open.</summary>
    [ObservableProperty]
    public partial bool IsFramed { get; set; }

    [ObservableProperty]
    public partial string PrimaryText { get; set; } = string.Empty;

    /// <summary>The primary action stays disabled until the flow behind it is built.</summary>
    [ObservableProperty]
    public partial bool IsPrimaryEnabled { get; set; }

    /// <summary>True while the primary action has just saved everything: its button shows a check and "Saved" until the next edit.</summary>
    [ObservableProperty]
    public partial bool IsPrimarySaved { get; set; }

    /// <summary>True while the primary action has run longer than the loading delay: its button shows a spinner and "Saving..." and ignores the pointer.</summary>
    [ObservableProperty]
    public partial bool IsPrimaryBusy { get; set; }

    /// <summary>True for Settings: the body shows the Settings sections.</summary>
    [ObservableProperty]
    public partial bool IsSettings { get; set; }

    /// <summary>True for F2: the body shows the Add product form.</summary>
    [ObservableProperty]
    public partial bool IsAddProduct { get; set; }

    /// <summary>True for F4: the body shows the Returns form.</summary>
    [ObservableProperty]
    public partial bool IsReturns { get; set; }

    /// <summary>The Stock adjustments form; the shell binds its "Adjustment applied" confirmation over the whole pop-up.</summary>
    public StockAdjustmentViewModel Adjustment => _adjustment;

    /// <summary>True for F3: the body shows the Stock adjustments form.</summary>
    [ObservableProperty]
    public partial bool IsStockAdjustment { get; set; }

    /// <summary>True while a placeholder message (a flow that is not built yet) is shown.</summary>
    [ObservableProperty]
    public partial bool ShowMessage { get; set; } = true;

    /// <summary>Esc, the X and the scrim. In the Add product, Stock adjustments and Returns confirmations Esc first steps back to the form.</summary>
    [RelayCommand]
    private void Close()
    {
        if (_popups.Current == PopupKind.AddItems && _addProduct.TryStepBack())
        {
            return;
        }

        if (_popups.Current == PopupKind.StockAdjustments && _adjustment.TryStepBack())
        {
            return;
        }

        if (_popups.Current == PopupKind.Returns && _returns.TryStepBack())
        {
            return;
        }

        if (IsConfirmingDiscard)
        {
            IsConfirmingDiscard = false;
            _pendingAdjustSkus = null;
            _pendingOpen = null;
            return;
        }

        if (HasUnsavedChanges())
        {
            IsConfirmingDiscard = true;
            return;
        }

        _popups.Close();
    }

    /// <summary>True while the "Discard unsaved changes?" question is showing over the pop-up.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingDiscard { get; set; }

    /// <summary>
    /// Every pop-up holds work that closing would lose: the Add / Edit product form, Settings edits, items in the sale, the return or the adjustment.
    /// Once a sale, return or adjustment is saved (its confirmation is in the done state) nothing is left to lose.
    /// </summary>
    public bool HasUnsavedChanges() => _popups.Current switch
    {
        PopupKind.AddItems => _addProduct.HasUnsavedChanges,
        PopupKind.Settings => _settingsForm.CanSave,
        PopupKind.PointOfSale => !_pointOfSale.IsCartEmpty && !(_pointOfSale.IsReviewOpen && _pointOfSale.IsSaved),
        PopupKind.StockAdjustments => _adjustment.Rows.Count > 0 && !(_adjustment.IsReviewOpen && !_adjustment.IsReviewing),
        PopupKind.Returns => (_returns.Lines.Count > 0 || _returns.ExchangeLines.Count > 0) && !(_returns.IsReviewOpen && !_returns.IsReviewing),
        _ => false,
    };

    [RelayCommand]
    private void KeepEditing()
    {
        IsConfirmingDiscard = false;
        _pendingAdjustSkus = null;
        _pendingOpen = null;
    }

    /// <summary>
    /// An F key pressed while another pop-up is open: with unsaved work the Discard / Keep editing question comes first, and Discard opens the
    /// pressed key's pop-up; without unsaved work it opens at once.
    /// </summary>
    public void RequestSwitch(Action open)
    {
        if (HasUnsavedChanges())
        {
            _pendingAdjustSkus = null;
            _pendingOpen = open;
            IsConfirmingDiscard = true;
            return;
        }

        open();
    }

    [RelayCommand]
    private void DiscardAndClose()
    {
        IsConfirmingDiscard = false;
        if (_pendingAdjustSkus is { } skus)
        {
            _pendingAdjustSkus = null;
            OpenAdjustStock(skus);
            return;
        }

        // Discarding empties the form, so the next open starts clean.
        switch (_popups.Current)
        {
            case PopupKind.PointOfSale:
                _pointOfSale.NewSaleCommand.Execute(null);
                break;
            case PopupKind.StockAdjustments:
                _adjustment.Reset();
                break;
            case PopupKind.Returns:
                _returns.Reset();
                break;
        }

        if (_pendingOpen is { } open)
        {
            // Another F key started this: its pop-up opens in place of the discarded one.
            _pendingOpen = null;
            open();
            return;
        }

        _popups.Close();
    }

    /// <summary>The shortcut in the edit form: unsaved changes are asked about first, then Stock adjustments opens with the product's variants.</summary>
    private void RequestAdjustStock(IReadOnlyList<string> skus)
    {
        if (HasUnsavedChanges())
        {
            _pendingAdjustSkus = skus;
            IsConfirmingDiscard = true;
            return;
        }

        OpenAdjustStock(skus);
    }

    private void OpenAdjustStock(IReadOnlyList<string> skus)
    {
        _popups.Show(PopupKind.StockAdjustments);
        foreach (var sku in skus)
        {
            _adjustment.AddByQuery(sku, exactOnly: true);
        }
    }

    [RelayCommand]
    private async Task PrimaryAsync()
    {
        using var busy = _primaryGate.Begin();
        if (_popups.Current == PopupKind.AddItems)
        {
            await _addProduct.SaveCommand.ExecuteAsync(null);
        }
        else if (_popups.Current == PopupKind.Returns)
        {
            _returns.ReviewCommand.Execute(null);
        }
        else if (_popups.Current == PopupKind.StockAdjustments)
        {
            _adjustment.ReviewCommand.Execute(null);
        }
        else if (_popups.Current == PopupKind.Settings)
        {
            _settingsForm.SaveCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void LogOut() => _session.SignOut(SignOutReason.UserRequested);

    /// <summary>
    /// Sign-out: the pop-up is closed and every form behind it emptied (nothing half-typed, no confirmation left open, no saved or busy button),
    /// so the next person never sees the last one's work. Settings reloads on its next open; here only what is sensitive goes.
    /// </summary>
    public void ResetForSignOut()
    {
        IsConfirmingDiscard = false;
        _popups.Close();
        _addProduct.Reset();
        _returns.Reset();
        _adjustment.Reset();
        _settingsForm.ResetForSignOut();
        _primaryGate.Reset();
        IsPrimarySaved = false;
        IsPrimaryBusy = false;
    }

    private string AddProductTitle()
    {
        var title = Text("Items", _addProduct.IsReceiving ? "ReceiveTitle" : _addProduct.IsEditing ? "EditTitle" : "Title");
        return _addProduct.Name.Length == 0 ? title : $"{title} – {_addProduct.Name}";
    }

    private string Text(string popup, string part) => _localizer[$"Popup_{popup}_{part}"];

    private void Refresh()
    {
        if (_popups.Current is not { } kind)
        {
            IsConfirmingDiscard = false;
            // Closing the pop-up also dismisses the Add product confirmation so it never shows over another pop-up.
            if (_addProduct.IsReviewOpen)
            {
                _addProduct.Reset();
            }

            // Same for a Returns confirmation.
            if (_returns.IsReviewOpen)
            {
                _returns.Reset();
            }

            if (_adjustment.IsReviewOpen)
            {
                _adjustment.Reset();
            }

            _settingsForm.Preferences.RevertGlass();
            if (!IsOpen)
            {
                return;
            }

            // Keep the last text so the pop-up does not change while it hides.
            IsOpen = false;
            _shown = null;
            return;
        }

        (Title, Subtitle, Glyph, Message, PrimaryText) = kind switch
        {
            PopupKind.PointOfSale => (
                Text("Sale", "Title"),
                Text("Sale", "Subtitle"),
                "",
                Text("Sale", "Message"),
                Text("Sale", "Primary")),
            PopupKind.AddItems => (
                Text("Items", "Title"),
                Text("Items", "Subtitle"),
                "",
                Text("Items", "Message"),
                Text("Items", "Primary")),
            PopupKind.StockAdjustments => (
                Text("Adjust", "Title"),
                Text("Adjust", "Subtitle"),
                "",
                Text("Adjust", "Message"),
                Text("Adjust", "Primary")),
            PopupKind.Returns => (
                Text("Returns", "Title"),
                Text("Returns", "Subtitle"),
                "",
                Text("Returns", "Message"),
                Text("Returns", "Primary")),
            PopupKind.Settings => (
                Text("Settings", "Title"),
                Text("Settings", "Subtitle"),
                "",
                Text("Settings", "Message"),
                Text("Settings", "Primary")),
            _ => (string.Empty, string.Empty, string.Empty, string.Empty, string.Empty),
        };

        IsSettings = kind == PopupKind.Settings;
        IsAddProduct = kind == PopupKind.AddItems;
        IsReturns = kind == PopupKind.Returns;
        IsStockAdjustment = kind == PopupKind.StockAdjustments;
        ShowMessage = !IsAddProduct && !IsStockAdjustment && !IsReturns && !IsSettings;

        // A language change refreshes the text only; a fresh open starts a fresh form.
        if (kind == PopupKind.AddItems && _shown != kind)
        {
            _addProduct.Reset();
        }

        if (kind == PopupKind.Returns)
        {
            if (_shown != kind)
            {
                _returns.Reset();
            }

            PrimaryText = _returns.PrimaryText;
        }

        if (kind == PopupKind.StockAdjustments && _shown != kind)
        {
            _adjustment.Reset();
        }

        // Settings starts fresh on every open; a language change only refreshes its text.
        if (kind == PopupKind.Settings)
        {
            if (_shown != kind)
            {
                _settingsForm.Reset();
            }
            else
            {
                _settingsForm.RefreshStrings();
            }
        }

        if (kind == PopupKind.AddItems)
        {
            Title = AddProductTitle();
            Subtitle = Text("Items", _addProduct.IsReceiving ? "ReceiveSubtitle" : _addProduct.IsEditing ? "EditSubtitle" : "Subtitle");
            PrimaryText = Text("Items", _addProduct.IsReceiving ? "ReceivePrimary" : _addProduct.IsEditing ? "EditPrimary" : "Primary");
        }

        _shown = kind;
        IsPrimaryEnabled = kind switch
        {
            PopupKind.AddItems => _addProduct.CanSave && !_addProduct.IsReviewOpen,
            PopupKind.StockAdjustments => _adjustment.CanApply && !_adjustment.IsReviewOpen,
            PopupKind.Returns => _returns.CanSave && !_returns.IsReviewOpen,
            PopupKind.Settings => _settingsForm.CanSave,
            _ => false,
        };
        IsPrimarySaved = kind == PopupKind.Settings && _settingsForm.IsSaved;
        IsPointOfSale = kind == PopupKind.PointOfSale;
        IsFramed = !IsPointOfSale;
        IsOpen = true;
    }
}
