using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Feedback;
using Estoq.App.ViewModels.Returns;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Sales;

namespace Estoq.App.ViewModels.Sales;

/// <summary>
/// State of the Sales page (docs/features/sales.md): KPI cards, period tabs, filters, the table (rows load on scroll) and the floating sale detail.
/// All filtering, ranges, paging and figures come from <c>Estoq.Core.Sales</c>; this class formats them and wires the buttons.
/// </summary>
public sealed partial class SalesViewModel : ObservableObject, IDisposable
{
    /// <summary>Rows added each time the table is scrolled near its end (no pager).</summary>
    public const int BatchSize = 25;

    private readonly ISalesService _sales;
    private readonly ISessionService _session;
    private readonly IPopupService _popups;
    private readonly ReturnsViewModel _returns;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _display;
    private readonly ISaleReceiptPrinter _printer;
    private readonly ISaleReceiptRenderer _renderer;
    private readonly ICsvExportService _exporter;
    private readonly IGlobalSearchService _globalSearch;
    private readonly ISaleVoidService _voids;

    // Paging state: the query the table shows, the cursor after its last loaded row, whether more rows follow, and how many sales match
    // in all (known once the aggregates have come back; null while they are running). Rows are read a page at a time, never all at once.
    private SalesQuery _query = new(new SalesFilter());
    private PageCursor? _next;
    private bool _hasMore;
    private int? _matches;
    private bool _hasFigures;
    private int _figuresVersion;
    private DateRange? _dates = DefaultDates();

    // The ticked values of the multi-select filters (the dropdowns edit these sets), and the sort.
    private readonly HashSet<string> _methods = [];
    private readonly HashSet<string> _staff = [];
    private SalesSort _sort = SalesSort.Date;
    private bool _sortDescending = true;

    // True while the view model changes its own bound state (rebuilding lists, moving selections), so those changes
    // are not mistaken for something the user did.
    private bool _building;

    public SalesViewModel(
        ISalesService sales,
        ISessionService session,
        IPopupService popups,
        ReturnsViewModel returns,
        ILocalizer localizer,
        ISaleReceiptPrinter printer,
        ISaleReceiptRenderer renderer,
        ICsvExportService exporter,
        IGlobalSearchService globalSearch,
        ISaleVoidService voids,
        IDisplayFormat display)
    {
        _display = display;
        _sales = sales;
        _session = session;
        _popups = popups;
        _returns = returns;
        _localizer = localizer;
        _printer = printer;
        _renderer = renderer;
        _exporter = exporter;
        _globalSearch = globalSearch;
        _voids = voids;

        CanExport = RolePermissions.IsAllowed(_session.Role, Permission.ExportCsv);
        _localizer.LanguageChanged += OnLanguageChanged;
        _display.Changed += OnDisplayChanged;

        // A receipt opened from the top bar search is selected when this page opens, or at once when it is already showing.
        _globalSearch.TargetRequested += OnSearchTargetRequested;
    }

    /// <summary>Reads the sales and applies a receipt chosen in the top bar search. The page calls it when it opens, behind its skeleton.</summary>
    public void Load()
    {
        Reload();
        ApplyPendingSearchTarget();
    }

    public ObservableCollection<SaleRowViewModel> Rows { get; } = [];

    public ObservableCollection<SaleDetailLineViewModel> DetailLines { get; } = [];

    public ObservableCollection<SalePaymentViewModel> DetailPayments { get; } = [];

    /// <summary>Export is for managers and owners (docs/product/roles-and-permissions.md).</summary>
    public bool CanExport { get; }

    private string Currency => _sales.BaseCurrency;

    // Filters

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MethodLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StaffLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SortLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SortDirectionGlyph { get; set; } = "";

    [ObservableProperty]
    public partial string SortDirectionToolTip { get; set; } = string.Empty;

    /// <summary>True when a filter, the search or a non-default date range is active: shows "Clear all".</summary>
    [ObservableProperty]
    public partial bool HasActiveFilters { get; set; }

    /// <summary>The date filter button's text: "All dates", or "Date: first – last".</summary>
    [ObservableProperty]
    public partial string DateButtonText { get; set; } = string.Empty;

    /// <summary>True while a date range filters the table: the button takes the active (gold) look.</summary>
    [ObservableProperty]
    public partial bool HasDateFilter { get; set; }

    [ObservableProperty]
    public partial string DateRangeText { get; set; } = string.Empty;

    // KPI cards

    [ObservableProperty]
    public partial string TotalSalesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TransactionsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ItemsSoldText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GrossProfitText { get; set; } = string.Empty;

    /// <summary>Gross profit reveals cost, so cashiers never see the card.</summary>
    [ObservableProperty]
    public partial bool ShowGrossProfit { get; set; }

    // Table and pager

    [ObservableProperty]
    public partial SaleRowViewModel? Selected { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial string FooterText { get; set; } = string.Empty;

    // Sale detail (HasSelection is true while it is open)

    [ObservableProperty]
    public partial bool HasSelection { get; set; }

    [ObservableProperty]
    public partial string DetailReceipt { get; set; } = string.Empty;

    [ObservableProperty]
    public partial SaleStatus DetailStatus { get; set; }

    [ObservableProperty]
    public partial string DetailStatusKind { get; set; } = "neutral";

    [ObservableProperty]
    public partial string DetailStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailStaffText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailItemsHeader { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailSubtotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailDiscountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailTaxLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailTaxText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailTotalText { get; set; } = string.Empty;

    public void Dispose()
    {
        _localizer.LanguageChanged -= OnLanguageChanged;
        _display.Changed -= OnDisplayChanged;
        _globalSearch.TargetRequested -= OnSearchTargetRequested;
    }

    private void OnSearchTargetRequested(object? sender, SearchHitKind kind)
    {
        if (kind == SearchHitKind.Receipt)
        {
            ApplyPendingSearchTarget();
        }
    }

    /// <summary>
    /// A receipt chosen in the top bar search, a notification or the Movements page: clears the filters and searches for the receipt number so just that sale is listed, loads rows until it is listed, then selects it,
    /// which opens its detail. A sale this user may not see (a cashier and someone else's sale) is simply not found.
    /// </summary>
    private void ApplyPendingSearchTarget()
    {
        if (_globalSearch.TakePending(SearchHitKind.Receipt) is not { } receipt)
        {
            return;
        }

        _building = true;
        _methods.Clear();
        _staff.Clear();
        // The search narrows the table to this one receipt; "Clear all" brings the full list back.
        SearchText = receipt;
        _building = false;
        _dates = null;
        Reload();

        // The search left just this receipt (or none, when this person may not see it): it is on the first page.
        Selected = Rows.FirstOrDefault(row => row.ReceiptNumber == receipt);
    }

    partial void OnSearchTextChanged(string value) => OnFilterChanged();

    partial void OnSelectedChanged(SaleRowViewModel? oldValue, SaleRowViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }

        ReturnSelectedCommand.NotifyCanExecuteChanged();
        VoidSelectedCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanVoidDetail));

        if (!_building)
        {
            ShowDetail(newValue);
        }
    }

    /// <summary>Dates are written again when the person saves a new date or time format in Preferences.</summary>
    private void OnDisplayChanged(object? sender, EventArgs e) => Reload(KeepDepth);

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        // Method ticks are held as words of the old language; staff names are the same in every language.
        _methods.Clear();
        Reload();
    }

    /// <summary>The rows to read again so the table keeps its scroll depth (a language, format or status change rewrites the rows already shown).</summary>
    private int KeepDepth => Math.Max(BatchSize, Rows.Count);

    private void OnFilterChanged()
    {
        if (_building)
        {
            return;
        }

        Reload();
    }

    /// <summary>The language of the dates shown.</summary>
    public CultureInfo Culture => _localizer.Culture;

    /// <summary>The range the page opens with and "Clear all" returns to: the last 30 days.</summary>
    private static DateRange DefaultDates() => DateRange.Of(QuickRange.Last30Days, DateOnly.FromDateTime(DateTime.Today));

    /// <summary>The date range the table is limited to, or null for all dates.</summary>
    public DateRange? Dates => _dates;

    /// <summary>Applies the range chosen in the date picker (null = all dates).</summary>
    public void ApplyDates(DateRange? range)
    {
        _dates = range;
        Reload();
    }

    // Dropdown contents. The page builds its flyouts from these when they open.

    public IReadOnlyList<string> MethodValues => PaymentMethods.All.Select(MethodWord).ToList();

    public IReadOnlyList<string> StaffValues =>
        _sales.GetStaffNames()
            .Concat(_staff)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>The ticked values of each multi-select filter. The dropdowns edit these sets and then call <see cref="FiltersChanged"/>.</summary>
    public ISet<string> SelectedMethods => _methods;

    public ISet<string> SelectedStaff => _staff;

    public IReadOnlyList<FilterOption> SortOptions =>
    [
        new FilterOption(nameof(SalesSort.Date), _localizer["Sales_SortDate"]),
        new FilterOption(nameof(SalesSort.Receipt), _localizer["Sales_SortReceipt"]),
        new FilterOption(nameof(SalesSort.Staff), _localizer["Sales_SortStaff"]),
        new FilterOption(nameof(SalesSort.Total), _localizer["Sales_SortTotal"]),
        new FilterOption(nameof(SalesSort.Items), _localizer["Sales_SortItems"]),
        new FilterOption(nameof(SalesSort.Tax), _localizer["Sales_SortTax"]),
        new FilterOption(nameof(SalesSort.Status), _localizer["Sales_SortStatus"]),
    ];

    public string SelectedSort => _sort.ToString();

    private string MethodWord(PaymentMethod method) => _localizer["Pos_Method_" + method];

    /// <summary>Called by a multi-select dropdown after it ticked or unticked a value.</summary>
    public void FiltersChanged() => OnFilterChanged();

    public void SelectSort(string? value)
    {
        _sort = Enum.TryParse<SalesSort>(value, out var parsed) ? parsed : SalesSort.Date;
        OnFilterChanged();
    }

    [RelayCommand]
    private void ToggleSortDirection()
    {
        _sortDescending = !_sortDescending;
        OnFilterChanged();
    }

    /// <summary>Clears every filter, the search and the date range (back to all sales). The sort stays as the user set it.</summary>
    [RelayCommand]
    private void ClearFilters()
    {
        _building = true;
        _methods.Clear();
        _staff.Clear();
        SearchText = string.Empty;
        _building = false;

        _dates = DefaultDates();
        Reload();
    }

    private string FilterLabel(HashSet<string> ticked, string allKey) => ticked.Count switch
    {
        0 => _localizer[allKey],
        1 => ticked.First(),
        _ => _localizer.Format("Sales_FilterSelected", ticked.Count.ToString("N0", _localizer.Culture)),
    };

    private SalesFilter BuildFilter() => new(
        _dates,
        SearchText,
        PaymentMethods.All.Where(method => _methods.Contains(MethodWord(method))).ToList(),
        _staff.ToList());

    /// <summary>
    /// Reads the first page the filters match (<paramref name="size"/> rows), then rebuilds the page of rows, the footer and the detail panel.
    /// The KPI cards and the match count come from SQL aggregates that run off the UI thread and fill in when they are ready.
    /// </summary>
    private void Reload(int size = BatchSize)
    {
        _query = new SalesQuery(BuildFilter(), _sort, _sortDescending);
        var page = _sales.GetPage(_query, null, 0, size);
        _next = page.Next;
        _hasMore = page.HasMore;
        _matches = null;

        MethodLabel = FilterLabel(_methods, "Sales_AllMethods");
        StaffLabel = FilterLabel(_staff, "Sales_AllStaff");
        SortLabel = SortOptions.First(option => option.Value == _sort.ToString()).Label;
        SortDirectionGlyph = _sortDescending ? "" : "";
        SortDirectionToolTip = _localizer[_sortDescending ? "Sales_SortDescending" : "Sales_SortAscending"];
        HasActiveFilters = _methods.Count > 0 || _staff.Count > 0
            || SearchText.Trim().Length > 0 || _dates != DefaultDates();

        ShowGrossProfit = RolePermissions.IsAllowed(_session.Role, Permission.SeeCostsAndMargins);
        DateRangeText = BuildRangeText();
        HasDateFilter = _dates is not null;
        DateButtonText = _dates is { } dates
            ? _localizer.Format("Sales_DateLabel", _display.Date(dates.From), _display.Date(dates.To))
            : _localizer["Sales_AllDates"];

        var previouslySelected = Selected?.ReceiptNumber;
        _building = true;
        Rows.Clear();
        AddRows(page.Rows);

        IsEmpty = Rows.Count == 0;
        // The detail is open only after a click: it stays on the same sale when that sale is still listed, otherwise it closes.
        Selected = previouslySelected is null ? null : Rows.FirstOrDefault(row => row.ReceiptNumber == previouslySelected);
        _building = false;
        UpdateFooter();

        ShowDetail(Selected);
        _ = RefreshFiguresAsync(_query);
    }

    /// <summary>
    /// Figures describe everything the filters match, not only the page on screen. They are aggregates in SQL (slower on the encrypted database),
    /// so they run on a worker; an answer that arrives after the filters moved on is dropped. Until the first answer the cards show a dash.
    /// </summary>
    private async Task RefreshFiguresAsync(SalesQuery query)
    {
        var version = ++_figuresVersion;
        if (!_hasFigures)
        {
            TotalSalesText = TransactionsText = ItemsSoldText = GrossProfitText = "—";
        }

        SalesFigures figures;
        try
        {
            figures = await Task.Run(() => _sales.GetFigures(query));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            return;
        }

        if (version != _figuresVersion)
        {
            return;
        }

        var culture = _localizer.Culture;
        var summary = figures.Summary;
        TotalSalesText = CurrencyFormat.Amount(summary.TotalSales, Currency, culture);
        TransactionsText = summary.Transactions.ToString("N0", culture);
        ItemsSoldText = summary.ItemsSold.ToString("N0", culture);
        GrossProfitText = CurrencyFormat.Amount(summary.GrossProfit, Currency, culture);
        _hasFigures = true;
        _matches = figures.Matches;
        UpdateFooter();
    }

    private void AddRows(IEnumerable<SaleRecord> sales)
    {
        foreach (var sale in sales)
        {
            Rows.Add(new SaleRowViewModel(sale, Currency, _localizer, Rows.Count % 2 == 1));
        }
    }

    private void UpdateFooter()
    {
        var culture = _localizer.Culture;
        FooterText = Rows.Count == 0
            ? _localizer["Sales_ShowingNone"]
            : _localizer.Format("Sales_Showing", Rows.Count.ToString("N0", culture), _matches?.ToString("N0", culture) ?? "…");
    }

    /// <summary>Whether more sales match than the table shows so far.</summary>
    public bool HasMore => _hasMore;

    /// <summary>Reads and adds the next batch of rows (called when the table is scrolled near its end).</summary>
    public void LoadMore()
    {
        if (!_hasMore)
        {
            return;
        }

        var page = _sales.GetPage(_query, _next, Rows.Count, BatchSize);
        _next = page.Next;
        _hasMore = page.HasMore;
        AddRows(page.Rows);
        IsEmpty = Rows.Count == 0;
        UpdateFooter();
    }

    private string BuildRangeText() =>
        _dates is { } dates
            ? $"{_display.Date(dates.From)} – {_display.Date(dates.To)}"
            : _localizer["Sales_AllDates"];

    private void ShowDetail(SaleRowViewModel? row)
    {
        DetailLines.Clear();
        DetailPayments.Clear();
        HasSelection = row is not null;
        if (row is null)
        {
            return;
        }

        var sale = row.Sale;
        var culture = _localizer.Culture;
        DetailReceipt = sale.ReceiptNumber;
        DetailStatus = sale.Status;
        DetailStatusKind = row.StatusKind;
        OnPropertyChanged(nameof(CanVoidDetail));
        DetailStatusText = row.StatusText;
        DetailDateText = row.DateText;
        DetailStaffText = _localizer.Format("Sales_StaffLine", sale.Staff);
        DetailItemsHeader = _localizer.Format("Sales_ItemsHeader", sale.ItemCount.ToString("N0", culture));

        foreach (var line in sale.Lines)
        {
            DetailLines.Add(new SaleDetailLineViewModel(
                line.Name,
                line.Sku,
                CurrencyFormat.Amount(line.UnitPrice, Currency, culture),
                line.Quantity > 1 ? $"x{line.Quantity.ToString(culture)}" : string.Empty,
                CurrencyFormat.Amount(line.LineTotal, Currency, culture),
                DetailLines.Count % 2 == 1));
        }

        DetailSubtotalText = CurrencyFormat.Amount(sale.Totals.Subtotal, Currency, culture);
        DetailDiscountText = "-" + CurrencyFormat.Amount(sale.Totals.Discount, Currency, culture);
        DetailTaxLabel = _localizer.Format("Sales_TaxLabel", sale.TaxPercent.ToString("0.##", culture));
        DetailTaxText = CurrencyFormat.Amount(sale.Totals.Tax, Currency, culture);
        DetailTotalText = CurrencyFormat.Amount(sale.Totals.Total, Currency, culture);

        foreach (var payment in sale.Payments)
        {
            var isBase = string.Equals(payment.Currency, Currency, StringComparison.OrdinalIgnoreCase);
            DetailPayments.Add(new SalePaymentViewModel(
                _localizer["Pos_Method_" + payment.Method],
                CurrencyFormat.Amount(payment.Amount, payment.Currency, culture),
                isBase ? string.Empty : _localizer.Format("Sales_PaymentRate", Currency, payment.Rate.ToString("0.####", culture), payment.Currency),
                !isBase));
        }
    }

    /// <summary>Opens the till (F1).</summary>
    [RelayCommand]
    private void NewSale() => _popups.Show(PopupKind.PointOfSale);

    /// <summary>Writes exactly the filtered table (every sale the filters match, not only the rows loaded) to a CSV file and records the export for the audit log.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (!CanExport || Rows.Count == 0)
        {
            return;
        }

        var headers = new[]
        {
            _localizer["Sales_ColReceipt"],
            _localizer["Sales_ColDate"],
            _localizer["Sales_ColStaff"],
            _localizer["Sales_ColMethod"],
            _localizer["Sales_ColStatus"],
            _localizer["Sales_ColItems"],
            _localizer["Sales_ColTotal"],
            _localizer["Sales_ColTax"],
        };

        // The words are read here, on the UI thread; the worker only looks them up.
        var methodWords = Enum.GetValues<PaymentMethod>().ToDictionary(method => method, method => _localizer["Pos_Method_" + method]);
        var statusWords = Enum.GetValues<SaleStatus>().ToDictionary(status => status, status => _localizer["Sales_Status_" + status]);
        var query = _query;
        var exported = 0;
        var csv = await UserFeedback.RunAsync("Busy_Exporting", () => Task.Run(() => SalesCsv.Build(
            _sales.Export(query).Select(sale =>
            {
                exported++;
                return sale;
            }),
            headers,
            method => methodWords[method],
            status => statusWords[status])));

        var fileName = await _exporter.SaveAsync(_localizer["Sales_ExportFileName"], csv);
        if (fileName is null)
        {
            return;
        }

        _sales.RecordExport(exported);
        UserFeedback.Show(ToastKind.Success, _localizer.Format("Sales_Exported", exported.ToString("N0", _localizer.Culture), fileName));
    }

    /// <summary>Prints the receipt of the selected sale (F8).</summary>
    [RelayCommand]
    private async Task PrintReceiptAsync()
    {
        if (Selected is { } row)
        {
            await PrintReceiptOfAsync(row);
        }
    }

    /// <summary>Prints the receipt of a saved sale from the history. It is a copy, so it is marked as a reprint.</summary>
    public async Task PrintReceiptOfAsync(SaleRowViewModel row)
    {
        var receipt = _renderer.Compose(row.Sale, Currency, isReprint: true);
        if (!await _printer.PrintAsync(receipt))
        {
            UserFeedback.Error("Sales_PrintUnavailable");
        }
    }

    /// <summary>Opens the detail of a row (the row menu's View).</summary>
    public void View(SaleRowViewModel row) => Selected = row;

    /// <summary>A click on a row: opens its detail, updates it from another row, or closes it when that row is already open.</summary>
    public void ToggleRow(SaleRowViewModel row) => Selected = ReferenceEquals(Selected, row) ? null : row;

    /// <summary>Closes the floating detail and clears the row highlight.</summary>
    [RelayCommand]
    private void CloseDetail() => Selected = null;

    /// <summary>Starts a return from a sale: opens the returns pop-up with this receipt already looked up.</summary>
    public void StartReturn(SaleRowViewModel row)
    {
        if (SalesHistory.CanReturn(row.Sale))
        {
            _returns.PreloadReceipt(row.ReceiptNumber);
            _popups.Show(PopupKind.Returns);
        }
    }

    /// <summary>The detail's Return/exchange button: opens the returns pop-up with the open sale's receipt looked up.</summary>
    [RelayCommand(CanExecute = nameof(CanReturnSelected))]
    private void ReturnSelected()
    {
        if (Selected is { } row)
        {
            StartReturn(row);
        }
    }

    private bool CanReturnSelected() => Selected is { } row && CanReturn(row);

    /// <summary>Whether a return is offered for this sale (row menu and detail button).</summary>
    public static bool CanReturn(SaleRowViewModel row) => SalesHistory.CanReturn(row.Sale);

    // Void (docs/features/returns-and-voids.md): a reason always; a cashier also needs a manager's or owner's six-digit code.

    /// <summary>True while the void confirmation is open over the page.</summary>
    [ObservableProperty]
    public partial bool IsVoidOpen { get; set; }

    [ObservableProperty]
    public partial string VoidTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VoidReason { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VoidReasonError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VoidCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VoidCodeError { get; set; } = string.Empty;

    /// <summary>Shown under the form when the void is refused for a reason that is not a field (not allowed, not same day, locked).</summary>
    [ObservableProperty]
    public partial string VoidMessage { get; set; } = string.Empty;

    public bool HasVoidMessage => VoidMessage.Length > 0;

    partial void OnVoidMessageChanged(string value) => OnPropertyChanged(nameof(HasVoidMessage));

    /// <summary>Cashiers type an approval code; managers and owners void on their own.</summary>
    public bool VoidNeedsCode => RolePermissions.GetAccess(_session.Role, Permission.VoidSale) == Access.Approve;

    private string _voidReceipt = string.Empty;

    /// <summary>Whether a void is offered for this sale: allowed for the role, a completed sale, and sold today.</summary>
    public bool CanVoid(SaleRowViewModel row) =>
        RolePermissions.GetAccess(_session.Role, Permission.VoidSale) is Access.Yes or Access.Approve
        && row.Sale.Status == SaleStatus.Completed
        && row.Sale.SoldAt.Date == DateTime.Today;

    /// <summary>The detail's Void button: opens the confirmation for the open sale.</summary>
    [RelayCommand(CanExecute = nameof(CanVoidSelected))]
    private void VoidSelected()
    {
        if (Selected is { } row)
        {
            StartVoid(row);
        }
    }

    private bool CanVoidSelected() => Selected is { } row && CanVoid(row);

    /// <summary>Whether the detail shows the Void button: only while a void is allowed for the open sale.</summary>
    public bool CanVoidDetail => CanVoidSelected();

    /// <summary>Opens the void confirmation for a sale with an empty form.</summary>
    public void StartVoid(SaleRowViewModel row)
    {
        if (!CanVoid(row))
        {
            return;
        }

        _voidReceipt = row.ReceiptNumber;
        VoidTitle = _localizer.Format("Sales_VoidTitle", row.ReceiptNumber);
        ClearVoidForm();
        OnPropertyChanged(nameof(VoidNeedsCode));
        IsVoidOpen = true;
    }

    [RelayCommand]
    private void CancelVoid()
    {
        IsVoidOpen = false;
        ClearVoidForm();
    }

    [RelayCommand]
    private void ConfirmVoid()
    {
        VoidReasonError = VoidReason.Trim().Length == 0 ? _localizer["Sales_VoidReasonRequired"] : string.Empty;
        VoidCodeError = VoidNeedsCode && VoidCode.Trim().Length != 6 ? _localizer["Sales_VoidCodeRequired"] : string.Empty;
        VoidMessage = string.Empty;
        if (VoidReasonError.Length > 0 || VoidCodeError.Length > 0)
        {
            return;
        }

        var result = _voids.Void(_voidReceipt, VoidReason, VoidNeedsCode ? VoidCode : null);
        switch (result)
        {
            case VoidError.None:
                var receipt = _voidReceipt;
                IsVoidOpen = false;
                ClearVoidForm();
                UserFeedback.Success("Sales_VoidedToast", detail: receipt);
                Reload(KeepDepth);
                break;
            case VoidError.ReasonRequired:
                VoidReasonError = _localizer["Sales_VoidReasonRequired"];
                break;
            case VoidError.ApprovalRequired:
                VoidCodeError = _localizer["Sales_VoidCodeRequired"];
                break;
            case VoidError.ApprovalInvalid:
                VoidCodeError = _localizer["Sales_VoidCodeInvalid"];
                VoidCode = string.Empty;
                break;
            case VoidError.ApprovalLocked:
                var minutes = Math.Max(1, (int)Math.Ceiling((_voids.LockoutRemaining() ?? TimeSpan.FromMinutes(1)).TotalMinutes));
                VoidMessage = _localizer.Format("Sales_VoidLocked", minutes.ToString(_localizer.Culture));
                VoidCode = string.Empty;
                break;
            case VoidError.NotSameDay:
                VoidMessage = _localizer["Sales_VoidNotSameDay"];
                break;
            case VoidError.NotVoidable:
                VoidMessage = _localizer["Sales_VoidNotVoidable"];
                break;
            case VoidError.SaleNotFound:
                VoidMessage = _localizer["Sales_VoidNotFound"];
                break;
            default:
                VoidMessage = _localizer["Sales_VoidNotAllowed"];
                break;
        }
    }

    private void ClearVoidForm()
    {
        VoidReason = string.Empty;
        VoidCode = string.Empty;
        VoidReasonError = string.Empty;
        VoidCodeError = string.Empty;
        VoidMessage = string.Empty;
    }
}
