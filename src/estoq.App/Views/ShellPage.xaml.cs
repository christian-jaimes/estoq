using Estoq.App.Controls;
using Estoq.App.Services;
using Estoq.App.ViewModels;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Estoq.App.Views;

public sealed partial class ShellPage : Page
{
    public ShellPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<ShellViewModel>();
        PopupState = App.Current.Services.GetRequiredService<PopupViewModel>();
        Notifications = App.Current.Services.GetRequiredService<NotificationsViewModel>();
        var navigation = App.Current.Services.GetRequiredService<INavigationService>();
        InitializeComponent();

        // The search results close on Esc, on a click outside the search box and its results, and when a result is chosen. A click on a filter
        // chip inside the results is not "outside": it filters and the list stays open. handledEventsToo: pages and buttons handle their own clicks.
        FocusRelease.Attach(this);
        ApplySidebarWidth(ViewModel.SidebarWidth);
        if (PopupState.IsOpen)
        {
            EnsurePopupHost();
        }

        // The window is covered before its first frame, so the real sidebar and top bar never flash before the skeleton.
        ShellSkeleton.SidebarWidth = ViewModel.SidebarWidth;
        ShellSkeleton.Cover("shell", SidebarContainer, ContentColumn);
        navigation.Initialize(ContentFrame);
        Loaded += (_, _) => OpenFirstScreen(navigation);
        PopupState.PropertyChanged += OnPopupPropertyChanged;
        PopupState.AddProduct.PropertyChanged += OnAddProductPropertyChanged;
        PopupState.Adjustment.PropertyChanged += OnAdjustmentPropertyChanged;
        _localizer = App.Current.Services.GetRequiredService<ILocalizer>();
        Loaded += (_, _) => _localizer.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) => _localizer.LanguageChanged -= OnLanguageChanged;
    }

    private readonly ILocalizer _localizer;

    /// <summary>
    /// Opens the Dashboard behind the shell skeleton. While it is up the Dashboard loads without a skeleton of its own (it is covered), so the wait
    /// between sign-in and the first figures is one placeholder, not two in a row.
    /// </summary>
    private void OpenFirstScreen(INavigationService navigation)
    {
        var skeletons = App.Current.Services.GetRequiredService<ISkeletonService>();
        ShellSkeleton.Load("shell", () =>
        {
            skeletons.IsCovered = ShellSkeleton.Visibility == Visibility.Visible;
            try
            {
                navigation.NavigateTo(AppRoute.Dashboard);
            }
            finally
            {
                skeletons.IsCovered = false;
            }
        }, SidebarContainer, ContentColumn);
        WarmPopupHostLater();
    }
    private Storyboard? _sidebarStoryboard;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _sidebarFlipTimer;

    private void ApplySidebarWidth(double panelWidth)
    {
        SidebarPanel.Width = panelWidth;
        SidebarContainer.Width = panelWidth + ShellViewModel.SidebarButtonOverhang;
    }

    /// <summary>
    /// Slides the sidebar between rail and full width. The labels, logo and alignment change with the state, so the
    /// content fades out first, the state flips while it is invisible, and it fades back in as the panel settles:
    /// nothing visibly pops. The content is clipped to the panel meanwhile. With system animations off the width just changes.
    /// </summary>
    private void OnSidebarToggleClick(object sender, RoutedEventArgs e)
    {
        if (_sidebarStoryboard is not null)
        {
            return;
        }

        // Set the target state explicitly (never "toggle") so a late or repeated callback can't leave the width and labels out of step.
        var expand = !ViewModel.IsSidebarExpanded;
        var to = expand ? ShellViewModel.ExpandedWidth : ShellViewModel.CollapsedWidth;
        if (!new UISettings().AnimationsEnabled)
        {
            ApplySidebarWidth(to);
            ViewModel.IsSidebarExpanded = expand;
            return;
        }

        const int totalMilliseconds = Motion.SidebarMilliseconds;
        var from = SidebarPanel.Width;
        var easing = Motion.EaseInOut();
        var storyboard = new Storyboard();
        var total = TimeSpan.FromMilliseconds(totalMilliseconds);
        AddWidthAnimation(storyboard, SidebarPanel, from, to, total, easing);
        AddWidthAnimation(storyboard, SidebarContainer, from + ShellViewModel.SidebarButtonOverhang, to + ShellViewModel.SidebarButtonOverhang, total, easing);

        // Content opacity: gone by SidebarContentHiddenBy, hidden until SidebarContentShownAt, fully back at the end. The state flips at SidebarFlipAt.
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = 1 });
        fade.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Motion.SidebarContentHiddenBy)), Value = 0 });
        fade.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Motion.SidebarContentShownAt)), Value = 0 });
        fade.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(total), Value = 1 });
        Storyboard.SetTarget(fade, SidebarContent);
        Storyboard.SetTargetProperty(fade, "Opacity");
        storyboard.Children.Add(fade);

        // Kept in a field: a timer that only a local variable references can be collected before it ticks.
        _sidebarFlipTimer = DispatcherQueue.CreateTimer();
        _sidebarFlipTimer.Interval = TimeSpan.FromMilliseconds(Motion.SidebarFlipAt);
        _sidebarFlipTimer.IsRepeating = false;
        _sidebarFlipTimer.Tick += (_, _) => ViewModel.IsSidebarExpanded = expand;

        storyboard.Completed += (_, _) =>
        {
            storyboard.Stop();
            _sidebarStoryboard = null;
            _sidebarFlipTimer?.Stop();
            ViewModel.IsSidebarExpanded = expand;
            ApplySidebarWidth(to);
            SidebarContent.Opacity = 1;
        };
        _sidebarStoryboard = storyboard;
        storyboard.Begin();
        _sidebarFlipTimer.Start();
    }

    private static void AddWidthAnimation(Storyboard storyboard, FrameworkElement target, double from, double to, TimeSpan duration, EasingFunctionBase easing)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = duration,
            EasingFunction = easing,
            EnableDependentAnimation = true, // Width drives layout, so the animation must opt in.
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, "Width");
        storyboard.Children.Add(animation);
    }

    private void OnSidebarContentSizeChanged(object sender, SizeChangedEventArgs e) =>
        SidebarContent.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

    /// <summary>Static labels are read when a page is built, so a language change builds the shell again.</summary>
    private void OnLanguageChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(() => App.Current.MainWindow?.ShowShell(crossFade: false));

    public ShellViewModel ViewModel { get; }

    public PopupViewModel PopupState { get; }

    public NotificationsViewModel Notifications { get; }

    /// <summary>The window uses this area as its title bar so the app can be dragged from it.</summary>
    public UIElement TitleBarDragRegion => DragRegion;

    private void OnLogOutAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ViewModel.LogOutCommand.Execute(null);
        args.Handled = true;
    }

    private void OnPointOfSaleAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        Toggle(PopupState.IsPointOfSale, ViewModel.OpenPointOfSaleCommand);
        args.Handled = true;
    }

    private void OnAddItemsAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        Toggle(PopupState.IsAddProduct, ViewModel.OpenAddItemsCommand);
        args.Handled = true;
    }

    private void OnStockAdjustmentsAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        Toggle(PopupState.IsStockAdjustment, ViewModel.OpenStockAdjustmentsCommand);
        args.Handled = true;
    }

    private void OnReturnsAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        Toggle(PopupState.IsReturns, ViewModel.OpenReturnsCommand);
        args.Handled = true;
    }

    /// <summary>F1 to F4: the key opens its pop-up and, while it is open, closes it through the same path as Esc and the X, so unsaved work is asked about first.</summary>
    private void Toggle(bool isOpen, System.Windows.Input.ICommand open)
    {
        if (PopupState.IsOpen && isOpen)
        {
            PopupState.CloseCommand.Execute(null);
        }
        else if (PopupState.IsOpen)
        {
            // Another pop-up is open: with unsaved work the Discard / Keep editing question comes first and Discard opens this key's pop-up.
            PopupState.RequestSwitch(() => open.Execute(null));
        }
        else
        {
            open.Execute(null);
        }
    }

    private void OnFocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private void OnSearchTextChanged(SearchLookup sender, EventArgs args) =>
        sender.IsSuggestionListOpen = ViewModel.UpdateSearchResults(sender.Text);

    /// <summary>A filter chip above the results: receipts, products or all. The chip never takes focus, so the list stays open.</summary>
    private void OnSearchFilterClick(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag as string;
        SearchHitKind? kind = tag == "receipts" ? SearchHitKind.Receipt : tag == "products" ? SearchHitKind.Product : null;
        ViewModel.SetSearchFilter(kind);
        SearchBox.IsSuggestionListOpen = ViewModel.UpdateSearchResults(SearchBox.Text);
    }

    /// <summary>Choosing a result (click, or Enter on the highlighted one) opens its page with that receipt or product selected. Enter without a highlighted result opens the first one, so a scanned barcode or a typed receipt number goes straight to its record.</summary>
    private void OnSearchQuerySubmitted(SearchLookup sender, SearchQuerySubmittedEventArgs args)
    {
        if (args.IsScan && args.ChosenSuggestion is null)
        {
            // A scan: the dropdown is already open with its spinner; the lookup runs in the background and fills it in.
            args.Defer();
            _ = ShowScanResultsAsync(sender, args.QueryText);
            return;
        }

        var hit = args.ChosenSuggestion as SearchHit
            ?? (ViewModel.UpdateSearchResults(args.QueryText) ? ViewModel.SearchResults[0] : null);
        if (hit is not null)
        {
            sender.IsSuggestionListOpen = false;
            ViewModel.OpenSearchResult(hit);
        }
    }

    /// <summary>Fills the open dropdown with the scanned code's results. A code that matches exactly one record opens it, as before; several stay listed to choose from.</summary>
    private async Task ShowScanResultsAsync(SearchLookup sender, string code)
    {
        try
        {
            await ViewModel.UpdateSearchResultsAsync(code);
        }
        finally
        {
            sender.EndLoading();
        }

        if (ViewModel.SearchResults.Count == 1)
        {
            sender.IsSuggestionListOpen = false;
            ViewModel.OpenSearchResult(ViewModel.SearchResults[0]);
        }
    }

    private bool _popupHostReady;

    /// <summary>
    /// Builds the pop-up host (see the x:Load note on PopupOverlay in the XAML): the first pop-up to open, or the background warm-up, calls it.
    /// Safe to call again; only the first call does anything.
    /// </summary>
    private void EnsurePopupHost()
    {
        if (_popupHostReady)
        {
            return;
        }

        _popupHostReady = true;
        FindName(nameof(PopupOverlay));
        PopupFrame.RenderTransform = new CompositeTransform();
        PosView.RenderTransform = new CompositeTransform();
        if (PopupState.IsOpen)
        {
            PopupOverlay.Visibility = Visibility.Visible;
            PopupOverlay.Opacity = 1;
        }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _warmTimer;

    /// <summary>Builds the pop-up host a few seconds after the shell opens, while nobody is clicking yet, so the first F-key still opens at once.</summary>
    private void WarmPopupHostLater()
    {
        _warmTimer = DispatcherQueue.CreateTimer();
        _warmTimer.Interval = TimeSpan.FromSeconds(3);
        _warmTimer.IsRepeating = false;
        _warmTimer.Tick += (_, _) =>
        {
            _warmTimer?.Stop();
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, EnsurePopupHost);
            ViewModel.WarmSearch();
        };
        _warmTimer.Start();
    }

    private void OnPopupPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PopupViewModel.IsOpen))
        {
            return;
        }

        EnsurePopupHost();
        AnimatePopup(PopupState.IsOpen);
        if (PopupState.IsOpen)
        {
            // Wait for the overlay to become visible, then move focus inside so Esc and Tab act on the pop-up.
            DispatcherQueue.TryEnqueue(() => _ = PopupState.IsPointOfSale ? PosView.FocusStart() : PopupFrame.FocusFirst());
        }
    }

    /// <summary>Tells the theme service where the button is, so the new theme grows out of it. Runs before the command.</summary>
    private void OnThemeToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement button)
        {
            var centre = button.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(button.ActualWidth / 2, button.ActualHeight / 2));
            App.Current.Services.GetRequiredService<IThemeService>().RevealOrigin = centre;
        }
    }

    private Storyboard? _popupStoryboard;

    /// <summary>
    /// Opening fades the scrim in while the pop-up rises 16 px into place; closing fades it out with a smaller drop, then
    /// collapses the overlay so it no longer takes input. With system animations off it just shows or hides.
    /// </summary>
    private void AnimatePopup(bool open)
    {
        _popupStoryboard?.Stop();
        _popupStoryboard = null;
        var frame = (CompositeTransform)PopupFrame.RenderTransform;
        var pos = (CompositeTransform)PosView.RenderTransform;

        void Settle()
        {
            PopupOverlay.Opacity = open ? 1 : 0;
            PopupOverlay.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            frame.TranslateY = 0;
            pos.TranslateY = 0;
        }

        if (!new UISettings().AnimationsEnabled)
        {
            Settle();
            return;
        }

        if (open)
        {
            PopupOverlay.Visibility = Visibility.Visible;
        }

        var duration = TimeSpan.FromMilliseconds(open ? Motion.PopupOverlayOpenMilliseconds : Motion.PopupOverlayCloseMilliseconds);
        var easing = Motion.EaseInOut();
        var storyboard = new Storyboard();
        AddAnimation(storyboard, PopupOverlay, "Opacity", PopupOverlay.Opacity, open ? 1 : 0, duration, easing);
        var startY = open ? 16 : frame.TranslateY;
        var endY = open ? 0 : 8;
        AddAnimation(storyboard, frame, "TranslateY", startY, endY, duration, easing);
        AddAnimation(storyboard, pos, "TranslateY", open ? 16 : pos.TranslateY, endY, duration, easing);
        storyboard.Completed += (_, _) =>
        {
            storyboard.Stop();
            _popupStoryboard = null;
            Settle();
        };
        _popupStoryboard = storyboard;
        storyboard.Begin();
    }

    private static void AddAnimation(Storyboard storyboard, DependencyObject target, string property, double from, double to, TimeSpan duration, EasingFunctionBase easing)
    {
        var animation = new DoubleAnimation { From = from, To = to, Duration = duration, EasingFunction = easing };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }

    /// <summary>Opening a notification marks it read; one that points at a record also closes the panel and opens that record.</summary>
    private void OnNotificationTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && Notifications.Open(id))
        {
            NotificationsFlyout.Hide();
        }
    }

    private void OnClearNotificationClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            Notifications.ClearCommand.Execute(id);
        }
    }

    private void OnAccountPointerEntered(object sender, PointerRoutedEventArgs e) => AccountHoverGear.Opacity = 1;

    private void OnAccountPointerExited(object sender, PointerRoutedEventArgs e) => AccountHoverGear.Opacity = 0;

    // Esc or X while a dialog is open over the pop-up closes only that dialog.
    private void OnPopupCloseRequested(object? sender, EventArgs e)
    {
        if (!DialogScope.TryCloseTop())
        {
            PopupState.CloseCommand.Execute(null);
        }
    }

    private void OnPopupPrimaryInvoked(object? sender, EventArgs e) => PopupState.PrimaryCommand.Execute(null);

    // Deferred like "Keep editing" on Confirm changes: hiding the question inside the click lets the tap that follows land on the dimmed area
    // behind it, which asks again (a second click was needed).
    private void OnDiscardKeepEditingClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PopupState.KeepEditingCommand.Execute(null));

    // The "same item?" buttons sit over the pop-up's dimmed area; running their action after the click has finished keeps the click from
    // reaching the dimmed area (which would close the pop-up) once the question has gone.
    private void OnStartFreshClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PopupState.AddProduct.StartFreshCommand.Execute(null));

    private void OnUseExistingClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PopupState.AddProduct.UseExistingCommand.Execute(null));

    private void OnDiscardAndCloseClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PopupState.DiscardAndCloseCommand.Execute(null));

    // Esc on the unsaved-changes question keeps editing; it never closes the pop-up behind it.
    private void OnDiscardEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        PopupState.KeepEditingCommand.Execute(null);
        args.Handled = true;
    }

    private void OnScrimTapped(object sender, TappedRoutedEventArgs e) => PopupState.CloseCommand.Execute(null);

    /// <summary>
    /// "Keep editing" hides only the Confirm changes card. Hiding it inside the click would let the tap that follows land on the
    /// scrim under it and close the whole pop-up, so the card is hidden after the tap has finished.
    /// </summary>
    private void OnKeepEditingClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PopupState.AddProduct.CancelConfirmCommand.Execute(null));

    /// <summary>Add product confirmation, left button: Cancel back to the form before saving, Close after it.</summary>
    private void OnAddReviewLeftClick(object sender, RoutedEventArgs e)
    {
        // Deferred like Keep editing: the tap must finish before the overlay hides, or it reaches the scrim and closes the pop-up.
        var addProduct = PopupState.AddProduct;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (addProduct.IsSaved)
            {
                PopupState.CloseCommand.Execute(null);
            }
            else
            {
                addProduct.CancelReviewCommand.Execute(null);
            }
        });
    }

    /// <summary>Add product confirmation, right button: Confirm before saving, nothing during the check, Add another product afterwards.</summary>
    private void OnAddReviewPrimaryClick(object sender, RoutedEventArgs e)
    {
        var addProduct = PopupState.AddProduct;
        if (addProduct.IsReviewing)
        {
            addProduct.ConfirmAddCommand.Execute(null);
        }
        else if (addProduct.IsDone)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => addProduct.AddAnotherCommand.Execute(null));
        }
    }

    /// <summary>Stock adjustment confirmation, left button: Cancel back to the form before saving, Close after it.</summary>
    private void OnAdjustReviewLeftClick(object sender, RoutedEventArgs e)
    {
        // Deferred like the Add product buttons: the tap must finish before the overlay hides, or it reaches the scrim and closes the pop-up.
        var adjustment = PopupState.Adjustment;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (adjustment.IsSaved)
            {
                PopupState.CloseCommand.Execute(null);
            }
            else
            {
                adjustment.CancelReviewCommand.Execute(null);
            }
        });
    }

    /// <summary>Stock adjustment confirmation, right button: Confirm before saving, nothing during the check, New adjustment afterwards.</summary>
    private void OnAdjustReviewPrimaryClick(object sender, RoutedEventArgs e)
    {
        var adjustment = PopupState.Adjustment;
        if (adjustment.IsReviewing)
        {
            adjustment.ConfirmCommand.Execute(null);
        }
        else if (adjustment.IsDone)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => adjustment.NewAdjustmentCommand.Execute(null));
        }
    }

    /// <summary>Moves focus to the adjustment confirmation's main button when it opens, so Enter confirms and Esc steps back.</summary>
    private void OnAdjustmentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_popupHostReady && e.PropertyName == nameof(ViewModels.StockAdjustments.StockAdjustmentViewModel.IsReviewOpen) && PopupState.Adjustment.IsReviewOpen)
        {
            DispatcherQueue.TryEnqueue(() => AdjustReviewPrimaryButton.Focus(FocusState.Programmatic));
        }
    }

    /// <summary>Moves focus to the confirmation's main button when it opens, so Enter confirms and Esc steps back.</summary>
    private void OnAddProductPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_popupHostReady && e.PropertyName == nameof(ViewModels.AddProduct.AddProductViewModel.IsReviewOpen) && PopupState.AddProduct.IsReviewOpen)
        {
            DispatcherQueue.TryEnqueue(() => AddReviewPrimaryButton.Focus(FocusState.Programmatic));
        }
    }

    /// <summary>Clicks inside the pop-up must not reach the scrim, which would close it.</summary>
    private void OnPopupTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);
}
