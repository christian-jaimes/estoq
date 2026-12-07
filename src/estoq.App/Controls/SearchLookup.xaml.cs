using System.Collections;
using System.Collections.Specialized;
using Estoq.Core.Scanning;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace Estoq.App.Controls;

/// <summary>Arguments of <see cref="SearchLookup.QuerySubmitted"/>: Enter pressed (or a result chosen).</summary>
public sealed class SearchQuerySubmittedEventArgs(object? chosenSuggestion, string queryText, bool isScan = false)
{
    /// <summary>
    /// True when a barcode scanner typed the text (a fast burst, see <see cref="ScanWatcher"/>), submitted without waiting for Enter. Hosts that
    /// fall back to "the best match" for typed text should accept only an exact barcode or SKU for a scan.
    /// </summary>
    public bool IsScan { get; } = isScan;

    /// <summary>The highlighted or clicked result, or null when Enter was pressed on the typed text alone.</summary>
    public object? ChosenSuggestion { get; } = chosenSuggestion;

    public string QueryText { get; } = queryText;

    /// <summary>True when the host said it is still working on the query (<see cref="Defer"/>) and will call <see cref="SearchLookup.EndLoading"/> itself.</summary>
    public bool IsDeferred { get; private set; }

    /// <summary>For a scan on a lookup with <see cref="SearchLookup.ScanOpensDropdown"/>: the host searches in the background and ends the spinner when done.</summary>
    public void Defer() => IsDeferred = true;
}

/// <summary>Arguments of <see cref="SearchLookup.SuggestionChosen"/>: a result was clicked or confirmed with Enter.</summary>
public sealed class SearchSuggestionChosenEventArgs(object selectedItem)
{
    public object SelectedItem { get; } = selectedItem;
}

/// <summary>
/// The shared search bar: the search field (<c>EqSearchTextBoxStyle</c>) plus its results dropdown, the POS scan panel as a reusable control.
/// It replaces the stock AutoSuggestBox everywhere: the dropdown is under our control (it is only ever opened or closed by this code, never by the
/// framework), rows are kept in place when the results change (see <see cref="CollectionSync"/>), the dropdown grows and shrinks with
/// <see cref="AccordionMotion"/>, and rows that stay slide to their new place. Hosts supply only the content: <see cref="ItemsSource"/>,
/// <see cref="ItemTemplate"/> (the row content), optional <see cref="ResultsHeader"/>, and the size.
/// </summary>
public sealed partial class SearchLookup : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(SearchLookup), new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText), typeof(string), typeof(SearchLookup), new PropertyMetadata(string.Empty, (d, e) => ((SearchLookup)d).Input.PlaceholderText = (string)e.NewValue));

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(object), typeof(SearchLookup), new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty ItemTemplateProperty = DependencyProperty.Register(
        nameof(ItemTemplate), typeof(DataTemplate), typeof(SearchLookup), new PropertyMetadata(null, (d, e) =>
        {
            foreach (Button row in ((SearchLookup)d).Rows.Children)
            {
                row.ContentTemplate = (DataTemplate?)e.NewValue;
            }
        }));

    public static readonly DependencyProperty ResultsHeaderProperty = DependencyProperty.Register(
        nameof(ResultsHeader), typeof(object), typeof(SearchLookup), new PropertyMetadata(null, (d, e) => ((SearchLookup)d).HeaderPresenter.Content = e.NewValue));

    public static readonly DependencyProperty NoResultsTitleProperty = DependencyProperty.Register(
        nameof(NoResultsTitle), typeof(string), typeof(SearchLookup), new PropertyMetadata(string.Empty, (d, e) => ((SearchLookup)d).NoResults.Title = (string)e.NewValue));

    public static readonly DependencyProperty NoResultsHintProperty = DependencyProperty.Register(
        nameof(NoResultsHint), typeof(string), typeof(SearchLookup), new PropertyMetadata(string.Empty, (d, e) => ((SearchLookup)d).NoResults.Hint = (string)e.NewValue));

    public static readonly DependencyProperty MaxSuggestionListHeightProperty = DependencyProperty.Register(
        nameof(MaxSuggestionListHeight), typeof(double), typeof(SearchLookup), new PropertyMetadata(320d, (d, e) => ((SearchLookup)d).RowsScroller.MaxHeight = (double)e.NewValue));

    public static readonly DependencyProperty IsSuggestionListOpenProperty = DependencyProperty.Register(
        nameof(IsSuggestionListOpen), typeof(bool), typeof(SearchLookup), new PropertyMetadata(false, (d, e) => ((SearchLookup)d).ApplyOpen()));

    private INotifyCollectionChanged? _observed;
    private bool _syncingText;
    private int _highlight = -1;
    private bool _outsideHookAttached;
    private readonly ScanWatcher _scanWatcher;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _typingTimer;

    public SearchLookup()
    {
        InitializeComponent();
        _scanWatcher = new ScanWatcher(Input, OnScanned);

        // Typing is searched once it pauses (60 ms), not per character: a scanner's burst is searched not at all when it turns out to be a scan, which is
        // submitted as a whole. Otherwise a 13-digit code ran 13 searches in a row, the first one before the rest of the code was even shown.
        _typingTimer = DispatcherQueue.CreateTimer();
        _typingTimer.IsRepeating = false;
        _typingTimer.Interval = TimeSpan.FromMilliseconds(60);
        _typingTimer.Tick += (_, _) =>
        {
            _typingTimer.Stop();
            if (!_scanWatcher.IsScanInProgress)
            {
                NotifyTextChanged();
                SetBusy(false);
            }
        };
        RowsScroller.MaxHeight = 320;
        Input.TextChanged += OnInputTextChanged;
        Input.PreviewKeyDown += OnInputKeyDown;
        Input.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (IsSuggestionListOpen && !IsFocusInside())
            {
                IsSuggestionListOpen = false;
            }
        });
        Host.SizeChanged += (_, _) => PlaceDropdown();
        RegisterPropertyChangedCallback(FontSizeProperty, (_, _) => ApplyLook());
        RegisterPropertyChangedCallback(CornerRadiusProperty, (_, _) => ApplyLook());
        Loaded += OnLoaded;
        Unloaded += (_, _) => Dropdown.IsOpen = false;
    }

    /// <summary>Raised when the user types or clears the field (not when the host sets <see cref="Text"/>).</summary>
    public event TypedEventHandler<SearchLookup, EventArgs>? TextChanged;

    public event TypedEventHandler<SearchLookup, SearchSuggestionChosenEventArgs>? SuggestionChosen;

    public event TypedEventHandler<SearchLookup, SearchQuerySubmittedEventArgs>? QuerySubmitted;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public object? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Content of one result row. The row itself (hover, highlight, divider, click) is drawn by the control.</summary>
    public DataTemplate? ItemTemplate
    {
        get => (DataTemplate?)GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    /// <summary>Optional header above the rows (the top bar search puts its filter chips here).</summary>
    public object? ResultsHeader
    {
        get => GetValue(ResultsHeaderProperty);
        set => SetValue(ResultsHeaderProperty, value);
    }

    /// <summary>
    /// Title of the empty state the dropdown shows when the typed text finds nothing (Strings.resx, EN + ES). Empty (default) = no such state, the
    /// dropdown just stays closed: right for fields where typing a new value is fine (brand, type). Every other search should set it.
    /// </summary>
    public string NoResultsTitle
    {
        get => (string)GetValue(NoResultsTitleProperty);
        set => SetValue(NoResultsTitleProperty, value);
    }

    /// <summary>Hint under <see cref="NoResultsTitle"/>.</summary>
    public string NoResultsHint
    {
        get => (string)GetValue(NoResultsHintProperty);
        set => SetValue(NoResultsHintProperty, value);
    }

    public double MaxSuggestionListHeight
    {
        get => (double)GetValue(MaxSuggestionListHeightProperty);
        set => SetValue(MaxSuggestionListHeightProperty, value);
    }

    public bool IsSuggestionListOpen
    {
        get => (bool)GetValue(IsSuggestionListOpenProperty);
        set => SetValue(IsSuggestionListOpenProperty, value);
    }

    /// <summary>The text box inside, for hosts that need its caret or selection.</summary>
    public TextBox InputBox => Input;

    /// <summary>Puts the cursor in the field.</summary>
    public new bool Focus(FocusState state) => Input.Focus(state);

    /// <summary>
    /// When true, a scan is looked up by the host in the background: it calls <see cref="SearchQuerySubmittedEventArgs.Defer"/> and, when the results are in,
    /// <see cref="EndLoading"/>. The spinner at the right of the field shows meanwhile. When false the host looks the code up before the handler returns.
    /// </summary>
    public bool ScanOpensDropdown { get; set; }

    private void SetBusy(bool busy)
    {
        ScanBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ScanBusy.IsActive = busy;
    }

    /// <summary>The background lookup is done: the spinner goes, and the results (or the no-results state) show, or the list closes when there is nothing.</summary>
    public void EndLoading()
    {
        SetBusy(false);
        IsSuggestionListOpen = Count > 0 ? Input.FocusState != FocusState.Unfocused : WantsNoResults;
        UpdateNoResults();
    }

    private int Count => ItemsSource is IEnumerable items ? items.Cast<object?>().Count() : 0;

    /// <summary>True when the dropdown should show the no-results state: opted in, text typed, field in use, and nothing found.</summary>
    private bool WantsNoResults => Count == 0 && !string.IsNullOrEmpty(NoResultsTitle) && !string.IsNullOrEmpty(Input.Text) && Input.FocusState != FocusState.Unfocused;

    /// <summary>Called a moment after the results changed to empty: shows the no-results state or closes the list.</summary>
    private void ShowNoResultsOrClose()
    {
        if (Count != 0)
        {
            return;
        }

        IsSuggestionListOpen = WantsNoResults;
        UpdateNoResults();
    }

    private void UpdateNoResults()
    {
        var show = Count == 0 && IsSuggestionListOpen;
        NoResults.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Footer.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        AccordionMotion.Refresh(ResultsPanel);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (SearchLookup)d;
        var text = (string)e.NewValue ?? string.Empty;
        if (box.Input.Text != text)
        {
            box._syncingText = true;
            box.Input.Text = text;
            box._syncingText = false;
            box._scanWatcher.Reset();
            box.Input.SelectionStart = text.Length;
        }
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (SearchLookup)d;
        if (box._observed is not null)
        {
            box._observed.CollectionChanged -= box.OnItemsChanged;
        }

        box._observed = e.NewValue as INotifyCollectionChanged;
        if (box._observed is not null)
        {
            box._observed.CollectionChanged += box.OnItemsChanged;
        }

        box.SyncRows();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncRows();

    /// <summary>
    /// Brings the rows in line with the results the same way <see cref="CollectionSync"/> does: rows that stay keep their place, gone rows are
    /// removed, new rows are inserted, so nothing flashes empty between keystrokes. Then the dropdown height follows.
    /// </summary>
    private void SyncRows()
    {
        var desired = (ItemsSource as IEnumerable)?.Cast<object?>().Where(item => item is not null).Select(item => item!).ToList() ?? [];
        for (var i = Rows.Children.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(((Button)Rows.Children[i]).Tag))
            {
                Rows.Children.RemoveAt(i);
            }
        }

        for (var index = 0; index < desired.Count; index++)
        {
            if (index < Rows.Children.Count && Equals(((Button)Rows.Children[index]).Tag, desired[index]))
            {
                continue;
            }

            var current = -1;
            for (var scan = index + 1; scan < Rows.Children.Count; scan++)
            {
                if (Equals(((Button)Rows.Children[scan]).Tag, desired[index]))
                {
                    current = scan;
                    break;
                }
            }

            if (current >= 0)
            {
                Rows.Children.Move((uint)current, (uint)index);
            }
            else
            {
                Rows.Children.Insert(index, CreateRow(desired[index]));
            }
        }

        SetHighlight(-1);
        if (desired.Count == 0)
        {
            // Nothing to show: the dropdown is hidden, as the POS suggestions are. Checked a moment later: while a host swaps its results the
            // collection can be empty for an instant between removing the old rows and adding the new ones, and that must not close the list.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowNoResultsOrClose);
        }
        else
        {
            UpdateNoResults();
        }

        AccordionMotion.Refresh(ResultsPanel);
    }

    private Button CreateRow(object item)
    {
        var row = new Button
        {
            Style = (Style)Application.Current.Resources["EqSearchRowButtonStyle"],
            Tag = item,
            Content = item,
            ContentTemplate = ItemTemplate,
        };
        row.Click += (_, _) => Choose(item);
        AccordionMotion.AnimateRow(row);
        return row;
    }

    private void Choose(object item)
    {
        IsSuggestionListOpen = false;
        SuggestionChosen?.Invoke(this, new SearchSuggestionChosenEventArgs(item));
        QuerySubmitted?.Invoke(this, new SearchQuerySubmittedEventArgs(item, Input.Text));
        Input.Focus(FocusState.Programmatic);
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingText)
        {
            return;
        }

        Text = Input.Text;
        _scanWatcher.TextChanged();

        if (Input.Text.Length == 0)
        {
            // Cleared: nothing is searched, and the list closes at once.
            _typingTimer.Stop();
            SetBusy(false);
            NotifyTextChanged();
            return;
        }

        // The spinner shows from the first character, so the person sees the search is working while the pause is awaited and the lookup runs.
        SetBusy(true);

        // The host is told once the typing pauses, never on the first character of a burst: that search would block the UI thread while the rest of the
        // scanned code waits in the queue, and the field would show only its first digit until the search ended.
        _typingTimer.Stop();
        _typingTimer.Start();
    }

    private void NotifyTextChanged()
    {
        TextChanged?.Invoke(this, EventArgs.Empty);

        // Like the stock box: results open the list, no results close it (the host may already have decided), or show the no-results state
        // when the host opted in. That is decided a moment later, so results that arrive right after the keystroke do not flash it.
        if (Count == 0)
        {
            if (!(IsSuggestionListOpen && WantsNoResults))
            {
                IsSuggestionListOpen = false;
            }

            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowNoResultsOrClose);
        }
        else if (Input.FocusState != FocusState.Unfocused)
        {
            IsSuggestionListOpen = true;
        }
    }

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var count = Rows.Children.Count;
        switch (e.Key)
        {
            case VirtualKey.Down when IsSuggestionListOpen && count > 0:
                SetHighlight(Math.Min(_highlight + 1, count - 1));
                e.Handled = true;
                break;
            case VirtualKey.Up when IsSuggestionListOpen && count > 0:
                SetHighlight(Math.Max(_highlight - 1, 0));
                e.Handled = true;
                break;
            case VirtualKey.Escape when IsSuggestionListOpen:
                IsSuggestionListOpen = false;
                e.Handled = true;
                break;
            case VirtualKey.Enter:
                if (IsSuggestionListOpen && _highlight >= 0 && _highlight < count)
                {
                    Choose(((Button)Rows.Children[_highlight]).Tag);
                }
                else
                {
                    QuerySubmitted?.Invoke(this, new SearchQuerySubmittedEventArgs(null, Input.Text));
                }

                e.Handled = true;
                break;
        }
    }

    /// <summary>A barcode scanner typed a code: closes the list and submits it like Enter, flagged as a scan (no Enter needed).</summary>
    private async void OnScanned(string code)
    {
        _typingTimer.Stop();
        var args = new SearchQuerySubmittedEventArgs(null, code, isScan: true);

        // The code is acknowledged at once: the spinner at the right of the field is painted before the lookup (on the UI thread, unless the host
        // defers it to the background) starts.
        IsSuggestionListOpen = false;
        SetBusy(true);
        try
        {
            await Services.ScreenSnapshot.NextFrameAsync();
            await Services.ScreenSnapshot.NextFrameAsync();
            QuerySubmitted?.Invoke(this, args);
        }
        finally
        {
            if (!args.IsDeferred)
            {
                SetBusy(false);
            }
        }
    }

    /// <summary>Row highlighted with Up/Down; -1 = none (Enter then submits the typed text). Drawn as the row's hover state, as in the POS.</summary>
    private void SetHighlight(int index)
    {
        _highlight = index;
        for (var i = 0; i < Rows.Children.Count; i++)
        {
            VisualStateManager.GoToState((Button)Rows.Children[i], i == index ? "PointerOver" : "Normal", false);
        }

        if (index >= 0 && index < Rows.Children.Count)
        {
            ((FrameworkElement)Rows.Children[index]).StartBringIntoView();
        }
    }

    private void ApplyOpen()
    {
        PlaceDropdown();
        Dropdown.IsOpen = IsSuggestionListOpen;
        UpdateNoResults();
        if (!IsSuggestionListOpen)
        {
            SetHighlight(-1);
        }
    }

    /// <summary>The dropdown is exactly as wide as the field and sits 4 px below it.</summary>
    private void PlaceDropdown()
    {
        ResultsPanel.Width = Host.ActualWidth;
        Dropdown.VerticalOffset = Host.ActualHeight;
        Dropdown.HorizontalOffset = 0;
    }

    private bool IsFocusInside()
    {
        if (XamlRoot is null || FocusManager.GetFocusedElement(XamlRoot) is not DependencyObject focused)
        {
            return false;
        }

        return IsWithin(focused);
    }

    private bool IsWithin(DependencyObject? element)
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, this))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A bigger field (the POS scan field) sets FontSize and CornerRadius on the lookup; they are handed to the text box.</summary>
    private void ApplyLook()
    {
        if (ReadLocalValue(FontSizeProperty) != DependencyProperty.UnsetValue)
        {
            Input.FontSize = FontSize;
        }

        if (ReadLocalValue(CornerRadiusProperty) != DependencyProperty.UnsetValue)
        {
            Input.CornerRadius = CornerRadius;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLook();
        PlaceDropdown();
        if (_outsideHookAttached || XamlRoot?.Content is not UIElement root)
        {
            return;
        }

        // A press anywhere outside the field and its dropdown closes the list.
        _outsideHookAttached = true;
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            if (IsSuggestionListOpen && !IsWithin(args.OriginalSource as DependencyObject))
            {
                IsSuggestionListOpen = false;
            }
        }), true);
    }
}
