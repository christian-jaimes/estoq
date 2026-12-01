using System.Globalization;
using Estoq.App.Controls;
using Estoq.App.Services;
using Estoq.App.ViewModels.PointOfSale;
using Estoq.Core.Sales;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;

namespace Estoq.App.Views.PointOfSale;

/// <summary>
/// The F1 pop-up. Behaviour lives in <see cref="PointOfSaleViewModel"/>; this file only moves focus and
/// forwards keys and flyout buttons that XAML cannot bind.
/// </summary>
public sealed partial class PointOfSaleView : UserControl
{
    private readonly IPopupService _popups;
    private Flyout? _activePaymentFlyout;
    private PaymentMethod? _activePaymentMethod;
    private Storyboard? _paymentInputErrorStoryboard;
    private string _lastValidPaymentAmount = string.Empty;
    private int _lastValidPaymentCaret;
    private bool _isRestoringPaymentAmount;

    public PointOfSaleView()
    {
        ViewModel = App.Current.Services.GetRequiredService<PointOfSaleViewModel>();
        _popups = App.Current.Services.GetRequiredService<IPopupService>();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public PointOfSaleViewModel ViewModel { get; }

    /// <summary>Puts the cursor in the scan field, or on the confirm button while the confirmation is open.</summary>
    public bool FocusStart() =>
        ViewModel.IsReviewOpen ? ReviewPrimaryButton.Focus(FocusState.Programmatic) : ScanInput.Focus(FocusState.Programmatic);

    /// <summary>Keeps keyboard focus on the confirmation's main button as it changes from Confirm to New sale.</summary>
    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PointOfSaleViewModel.IsReviewOpen) && ViewModel.IsReviewOpen)
        {
            DispatcherQueue.TryEnqueue(() => ReviewPrimaryButton.Focus(FocusState.Programmatic));
        }
        else if (e.PropertyName == nameof(PointOfSaleViewModel.IsDone) && ViewModel.IsDone)
        {
            DispatcherQueue.TryEnqueue(() => ReviewPrimaryButton.Focus(FocusState.Programmatic));
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => _popups.Close();

    /// <summary>Esc steps back from the confirmation to the sale; anywhere else it closes the pop-up like the X.</summary>
    private void OnEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ViewModel.IsReviewOpen && ViewModel.IsReviewing)
        {
            ViewModel.CancelReviewCommand.Execute(null);
            args.Handled = true;
        }
    }

    /// <summary>Cancel before the sale is saved, Close after it.</summary>
    private void OnReviewLeftClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsSaved)
        {
            _popups.Close();
        }
        else
        {
            ViewModel.CancelReviewCommand.Execute(null);
            DispatcherQueue.TryEnqueue(() => ScanInput.Focus(FocusState.Programmatic));
        }
    }

    /// <summary>Confirm sale before saving, nothing during the check, New sale afterwards.</summary>
    private void OnReviewPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsReviewing)
        {
            ViewModel.ConfirmSaleCommand.Execute(null);
        }
        else if (ViewModel.IsDone)
        {
            ViewModel.NewSaleCommand.Execute(null);
            DispatcherQueue.TryEnqueue(() => ScanInput.Focus(FocusState.Programmatic));
        }
    }

    private void OnReprintClick(object sender, RoutedEventArgs e) => ViewModel.ReprintReceiptCommand.Execute(null);

    /// <summary>Enter on a highlighted or clicked suggestion adds it; Enter on typed text scans it.</summary>
    private void OnScanQuerySubmitted(SearchLookup sender, SearchQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is SaleVariant variant)
        {
            ViewModel.AddVariant(variant);
        }
        else
        {
            ViewModel.ScanCommand.Execute(null);
        }
    }

    /// <summary>A typed quantity is applied when the box loses focus; Enter hands focus back to the scan field.</summary>
    private void OnQuantityCommit(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: CartLineViewModel line } box)
        {
            line.CommitQuantity(box.Text);
        }
    }

    private void OnQuantityKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ScanInput.Focus(FocusState.Programmatic);
            e.Handled = true;
        }
    }

    private void OnPaymentFlyoutOpening(object? sender, object e)
    {
        if (sender is not Flyout flyout)
        {
            return;
        }

        _activePaymentFlyout = flyout;
        _paymentInputErrorStoryboard?.Stop();
        _paymentInputErrorStoryboard = null;
        _lastValidPaymentAmount = string.Empty;
        _lastValidPaymentCaret = 0;
        ViewModel.AmountText = string.Empty;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (FindDescendant<Button>(flyout.Content as DependencyObject) is { Tag: PaymentMethod method })
            {
                _activePaymentMethod = method;
            }

            if (FindDescendant<TextBlock>(flyout.Content as DependencyObject) is { } currencySymbol)
            {
                currencySymbol.Text = ViewModel.CurrentCurrencySymbol;
            }

            if (FindDescendant<TextBox>(flyout.Content as DependencyObject) is { } input)
            {
                input.Text = string.Empty;
                ResetPaymentInputVisual(input);
                input.Focus(FocusState.Programmatic);
            }
        });
    }

    private void OnPaymentMethodClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PaymentMethod method } button)
        {
            _activePaymentMethod = method;
            ViewModel.SelectMethod(method);
            if (button.Flyout is Flyout flyout && !flyout.IsOpen)
            {
                flyout.ShowAt(button);
            }
        }
    }

    private void OnPaymentMethodPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Button { Tag: PaymentMethod method, Flyout: Flyout flyout } button)
        {
            return;
        }

        _activePaymentMethod = method;
        ViewModel.SelectMethod(method);
        if (!flyout.IsOpen)
        {
            flyout.ShowAt(button);
        }
    }

    private void OnPaymentAmountChanged(object sender, TextChangedEventArgs e)
    {
        if (_isRestoringPaymentAmount || sender is not TextBox input)
        {
            return;
        }

        var candidate = input.Text;
        if (IsNumericEntry(candidate))
        {
            _lastValidPaymentAmount = candidate;
            _lastValidPaymentCaret = input.SelectionStart;
            ViewModel.AmountText = candidate;
            return;
        }

        ShakePaymentInput(input);
        _isRestoringPaymentAmount = true;
        input.Text = _lastValidPaymentAmount;
        input.SelectionStart = Math.Min(_lastValidPaymentCaret, input.Text.Length);
        _isRestoringPaymentAmount = false;
    }

    private bool IsNumericEntry(string value)
    {
        var parts = value.Split([ViewModel.AmountDecimalSeparator], StringSplitOptions.None);
        return parts.Length <= 2 && parts.All(part => part.All(char.IsAsciiDigit));
    }

    private void OnPaymentAmountKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            if (_activePaymentMethod is PaymentMethod method)
            {
                SubmitPayment(method);
            }

            e.Handled = true;
        }
    }

    private void OnPaymentSubmit(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PaymentMethod method })
        {
            SubmitPayment(method);
        }
    }

    /// <summary>Commits only the current payment amount; sale completion remains a separate action.</summary>
    private void SubmitPayment(PaymentMethod method)
    {
        if (ViewModel.CanAddPayment && ViewModel.AddPayment(method))
        {
            _activePaymentFlyout?.Hide();
            _activePaymentFlyout = null;
            _activePaymentMethod = null;
        }
    }

    private static T? FindDescendant<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent is null)
        {
            return null;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private void ShakePaymentInput(TextBox input)
    {
        if (input.Parent is not Border border)
        {
            return;
        }

        _paymentInputErrorStoryboard?.Stop();
        var transform = ShakeMotion.Prepare(border);
        border.BorderBrush = ThemeBrushes.Get(border, "EqDangerBrush");
        var storyboard = new Storyboard();
        ShakeMotion.Add(storyboard, transform, 45, -4, 4, -2, 0);
        storyboard.Completed += (_, _) => ResetPaymentInputVisual(input);
        _paymentInputErrorStoryboard = storyboard;
        storyboard.Begin();
    }

    private static void ResetPaymentInputVisual(TextBox input)
    {
        if (input.Parent is not Border border)
        {
            return;
        }

        if (border.RenderTransform is CompositeTransform transform)
        {
            transform.TranslateX = 0;
        }

        border.BorderBrush = ThemeBrushes.Get(border, "EqBorderBrush");
    }

    private void OnDiscountOpening(object? sender, object e)
    {
        ViewModel.PrepareDiscountEditor();
    }

    private void OnDiscountPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }
            || !decimal.TryParse(tag, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent))
        {
            return;
        }

        if (ViewModel.TryApplyDiscountPreset(percent))
        {
            DiscountFlyout.Hide();
            ScanInput.Focus(FocusState.Programmatic);
        }
        else if (ViewModel.NeedsApproval)
        {
            DispatcherQueue.TryEnqueue(() => DiscountApprovalInput.Focus(FocusState.Programmatic));
        }
    }

    private void OnDiscountKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            OnDiscountApply(sender, e);
            e.Handled = true;
        }
    }

    private void OnDiscountApply(object sender, RoutedEventArgs e)
    {
        if (ViewModel.TryApplyDiscount())
        {
            DiscountFlyout.Hide();
            ScanInput.Focus(FocusState.Programmatic);
        }
    }

    private void OnDiscountRemove(object sender, RoutedEventArgs e)
    {
        ViewModel.RemoveDiscountCommand.Execute(null);
        DiscountFlyout.Hide();
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);
}
