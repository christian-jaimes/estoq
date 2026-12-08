using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Feedback;
using Estoq.Core.Inventory;
using Estoq.Core.Movements;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;

namespace Estoq.App.ViewModels.Movements;

/// <summary>
/// State of the Movements page (docs/features/movements.md): KPI cards, filters, the table (rows load on scroll) and the floating movement detail.
/// All filtering, sorting and figures come from <c>Estoq.Core.Movements</c>; this class formats them and wires the buttons.
/// </summary>
public sealed partial class MovementsViewModel : ObservableObject, IDisposable
{
    /// <summary>Rows added each time the table is scrolled near its end (no pager).</summary>
    public const int BatchSize = 25;

    private readonly IProductImages _images;
    private readonly IMovementsService _movements;
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _display;
    private readonly ICsvExportService _exporter;
    private readonly IMovementNavigator _navigator;
    private readonly IGlobalSearchService _globalSearch;
    private readonly IInventoryService _inventory;
    private string _detailProductId = string.Empty;

    // Paging state: the query the table shows, the cursor after its last loaded row, whether more rows follow, and how many movements match
    // in all (known once the aggregates have come back; null while they are running). Rows are read a page at a time, never all at once.
    private MovementQuery _query = new(new MovementFilter());
    private PageCursor? _next;
    private bool _hasMore;
    private int? _matches;
    private bool _hasFigures;
    private int _figuresVersion;
    private DateRange? _dates = DefaultDates();

    // The ticked values of the multi-select filters (the dropdowns edit these sets), and the sort.
    private readonly HashSet<string> _kinds = [];
    private readonly HashSet<string> _staff = [];
    private MovementSort _sort = MovementSort.Date;
    private bool _sortDescending = true;

    // True while the view model changes its own bound state (rebuilding lists, moving selections), so those changes
    // are not mistaken for something the user did.
    private bool _building;

    public MovementsViewModel(
        IMovementsService movements,
        ISessionService session,
        ILocalizer localizer,
        IMovementNavigator navigator,
        IGlobalSearchService globalSearch,
        IInventoryService inventory,
        IDisplayFormat display,
        ICsvExportService exporter,
        IProductImages images)
    {
        _images = images;
        _display = display;
        _exporter = exporter;
        _inventory = inventory;
        _movements = movements;
        _session = session;
        _localizer = localizer;
        _navigator = navigator;
        _globalSearch = globalSearch;

        _localizer.LanguageChanged += OnLanguageChanged;
        _display.Changed += OnDisplayChanged;

        // A movement opened from a notification is selected when this page opens, or at once when it is already showing.
        _navigator.TargetRequested += OnTargetRequested;
    }

    /// <summary>Reads the movements and applies a movement chosen elsewhere. The page calls it when it opens, behind its skeleton.</summary>
    public void Load()
    {
        Reload();
        ApplyPendingTarget();
    }

    public ObservableCollection<MovementRowViewModel> Rows { get; } = [];

    /// <summary>The language of the dates shown.</summary>
    public CultureInfo Culture => _localizer.Culture;

    /// <summary>The range the page opens with and "Clear all" returns to: the last 30 days.</summary>
    private static DateRange DefaultDates() => DateRange.Of(QuickRange.Last30Days, DateOnly.FromDateTime(DateTime.Today));

    /// <summary>The date range the table is limited to, or null for all dates.</summary>
    public DateRange? Dates => _dates;

    private string Currency => _movements.BaseCurrency;

    // Filters

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string KindLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StaffLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SortLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SortDirectionGlyph { get; set; } = "";

    [ObservableProperty]
    public partial string SortDirectionToolTip { get; set; } = string.Empty;

    /// <summary>True when a filter, the search or a date range is active: shows "Clear all".</summary>
    [ObservableProperty]
    public partial bool HasActiveFilters { get; set; }

    [ObservableProperty]
    public partial string DateButtonText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDateFilter { get; set; }

    // KPI cards (over everything the filters match, not only the rows loaded)

    [ObservableProperty]
    public partial string MovementsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UnitsInText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UnitsOutText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NetText { get; set; } = string.Empty;

    // Table

    [ObservableProperty]
    public partial MovementRowViewModel? Selected { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial string FooterText { get; set; } = string.Empty;

    // Detail (HasSelection is true while it is open)

    [ObservableProperty]
    public partial bool HasSelection { get; set; }

    [ObservableProperty]
    public partial string DetailId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailKindText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailKindBadge { get; set; } = "neutral";

    [ObservableProperty]
    public partial string DetailDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailStaffText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailLocationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailProductName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailVariantText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailSkuText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailColourHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DetailHasSwatch { get; set; }

    [ObservableProperty]
    public partial string DetailQuantityText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DetailIsIncoming { get; set; }

    [ObservableProperty]
    public partial string DetailPriceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailCostText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailValueText { get; set; } = string.Empty;

    /// <summary>Unit cost reveals margin, so cashiers never see it (docs/product/roles-and-permissions.md).</summary>
    [ObservableProperty]
    public partial bool ShowCost { get; set; }

    /// <summary>Export is for managers and owners (docs/product/roles-and-permissions.md).</summary>
    [ObservableProperty]
    public partial bool CanExport { get; set; }

    [ObservableProperty]
    public partial string DetailReferenceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailNoteText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DetailHasNote { get; set; }

    /// <summary>True when the open movement belongs to a receipt, so "View sale" is offered.</summary>
    [ObservableProperty]
    public partial bool DetailHasReceipt { get; set; }

    /// <summary>True when the open movement's product is still listed in Inventory, so "View product" is offered (every type; sales and returns also offer "View sale").</summary>
    [ObservableProperty]
    public partial bool DetailHasProduct { get; set; }

    /// <summary>"View product" sits beside "View sale" (second column) for sales and returns, and fills the row alone for every other type.</summary>
    public int DetailProductColumn => DetailHasReceipt ? 1 : 0;

    public int DetailProductSpan => DetailHasReceipt ? 1 : 2;

    partial void OnDetailHasReceiptChanged(bool value)
    {
        OnPropertyChanged(nameof(DetailProductColumn));
        OnPropertyChanged(nameof(DetailProductSpan));
    }

    public void Dispose()
    {
        _localizer.LanguageChanged -= OnLanguageChanged;
        _display.Changed -= OnDisplayChanged;
        _navigator.TargetRequested -= OnTargetRequested;
    }

    /// <summary>Writes exactly the filtered table (every movement the filters match, not only the rows loaded) to a CSV file of the user's choice.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (!CanExport || Rows.Count == 0)
        {
            return;
        }

        // Dates are ISO and numbers culture-free so the file reads the same in any spreadsheet (like the sales export).
        var invariant = CultureInfo.InvariantCulture;
        var showCost = ShowCost;
        var headers = new List<string>
        {
            _localizer["Movements_ColId"],
            _localizer["Movements_ColDate"],
            _localizer["Movements_ColType"],
            _localizer["Movements_ColProduct"],
            _localizer["Movements_ColSku"],
            _localizer["Movements_ColSize"],
            _localizer["Movements_ColColour"],
            _localizer["Movements_ColStaff"],
            _localizer["Movements_ColLocation"],
            _localizer["Movements_ColQuantity"],
            _localizer["Movements_UnitPrice"],
        };
        if (showCost)
        {
            headers.Add(_localizer["Movements_UnitCost"]);
        }

        headers.Add(_localizer["Movements_Value"]);
        headers.Add(_localizer["Movements_Reference"]);
        headers.Add(_localizer["Movements_Note"]);

        // The words are read here, on the UI thread; the worker only looks them up.
        var kindWords = Enum.GetValues<MovementKind>().ToDictionary(kind => kind, KindWord);
        var query = _query;
        var rows = await UserFeedback.RunAsync("Busy_Exporting", () => Task.Run(() => _movements.Export(query).Select(movement =>
        {
            var cells = new List<string>
            {
                movement.Id,
                movement.At.ToString("yyyy-MM-dd HH:mm", invariant),
                kindWords[movement.Kind],
                movement.ProductName,
                movement.Sku,
                movement.Size ?? string.Empty,
                movement.Colour ?? string.Empty,
                movement.Staff,
                movement.Location,
                movement.Quantity.ToString(invariant),
                movement.UnitPrice.ToString("0.00", invariant),
            };
            if (showCost)
            {
                cells.Add(movement.UnitCost.ToString("0.00", invariant));
            }

            cells.Add(movement.Value.ToString("0.00", invariant));
            cells.Add(movement.ReceiptNumber);
            cells.Add(movement.Description);
            return (IReadOnlyList<string>)cells;
        }).ToList()));

        string? saved;
        try
        {
            saved = await _exporter.SaveAsync($"{_localizer["Movements_ExportFileName"]}-{DateTime.Now:yyyy-MM-dd}", CsvText.Build(headers, rows));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UserFeedback.Error("Movements_ExportFailed");
            return;
        }

        if (saved is not null)
        {
            // TODO(back end): an export writes an audit log entry (docs/product/roles-and-permissions.md).
            UserFeedback.Show(ToastKind.Success, _localizer.Format("Movements_Exported", rows.Count.ToString("N0", _localizer.Culture), saved));
        }
    }

    private void OnTargetRequested(object? sender, EventArgs e) => ApplyPendingTarget();

    /// <summary>
    /// A movement chosen from elsewhere (a notification): clears the filters and the sort (newest first) so nothing hides it, reads just enough
    /// rows to list it, then selects it, which opens its detail. An id that is not listed is ignored. A product chosen from Inventory's History tab
    /// clears the filters and searches for that product's name instead, so only its movements are listed.
    /// </summary>
    private void ApplyPendingTarget()
    {
        var id = _navigator.TakePending();
        var search = _navigator.TakePendingSearch();
        if (id is null && search is null)
        {
            return;
        }

        _building = true;
        _kinds.Clear();
        _staff.Clear();
        SearchText = search ?? string.Empty;
        _building = false;
        _dates = null;
        if (id is null)
        {
            Reload();
            return;
        }

        // How many rows come before it (newest first) tells how many to read so it is on screen; the page is read once.
        _sort = MovementSort.Date;
        _sortDescending = true;
        var position = _movements.PositionOf(BuildFilter(), id);
        Reload(position is { } index ? MovementsHistory.RowsToReveal(index, BatchSize, BatchSize) : BatchSize);
        if (position is not null)
        {
            Selected = Rows.FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    partial void OnSearchTextChanged(string value) => OnFilterChanged();

    partial void OnSelectedChanged(MovementRowViewModel? oldValue, MovementRowViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }

        ViewSaleCommand.NotifyCanExecuteChanged();
        ViewProductCommand.NotifyCanExecuteChanged();

        if (!_building)
        {
            ShowDetail(newValue);
        }
    }

    /// <summary>Dates are written again when the person saves a new date or time format in Preferences.</summary>
    private void OnDisplayChanged(object? sender, EventArgs e) => Reload(KeepDepth);

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        // Type ticks are held as words of the old language; staff names are the same in every language.
        _kinds.Clear();
        Reload();
    }

    /// <summary>The rows to read again so the table keeps its scroll depth (a language or format change rewrites the rows already shown).</summary>
    private int KeepDepth => Math.Max(BatchSize, Rows.Count);

    private void OnFilterChanged()
    {
        if (_building)
        {
            return;
        }

        Reload();
    }

    /// <summary>Applies the range chosen in the date picker (null = all dates).</summary>
    public void ApplyDates(DateRange? range)
    {
        _dates = range;
        Reload();
    }

    // Dropdown contents. The page builds its flyouts from these when they open.

    public IReadOnlyList<string> KindValues => Enum.GetValues<MovementKind>().Select(KindWord).ToList();

    public IReadOnlyList<string> StaffValues => _movements.GetStaffNames()
        .Concat(_staff)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    /// <summary>The ticked values of each multi-select filter. The dropdowns edit these sets and then call <see cref="FiltersChanged"/>.</summary>
    public ISet<string> SelectedKinds => _kinds;

    public ISet<string> SelectedStaff => _staff;

    public IReadOnlyList<FilterOption> SortOptions =>
    [
        new FilterOption(nameof(MovementSort.Date), _localizer["Movements_SortDate"]),
        new FilterOption(nameof(MovementSort.Type), _localizer["Movements_SortType"]),
        new FilterOption(nameof(MovementSort.Product), _localizer["Movements_SortProduct"]),
        new FilterOption(nameof(MovementSort.Quantity), _localizer["Movements_SortQuantity"]),
        new FilterOption(nameof(MovementSort.Staff), _localizer["Movements_SortStaff"]),
    ];

    public string SelectedSort => _sort.ToString();

    private string KindWord(MovementKind kind) => MovementRowViewModel.KindWord(kind, _localizer);

    /// <summary>Called by a multi-select dropdown after it ticked or unticked a value.</summary>
    public void FiltersChanged() => OnFilterChanged();

    public void SelectSort(string? value)
    {
        _sort = Enum.TryParse<MovementSort>(value, out var parsed) ? parsed : MovementSort.Date;
        OnFilterChanged();
    }

    [RelayCommand]
    private void ToggleSortDirection()
    {
        _sortDescending = !_sortDescending;
        OnFilterChanged();
    }

    /// <summary>Clears every filter, the search and the date range (back to all movements). The sort stays as the user set it.</summary>
    [RelayCommand]
    private void ClearFilters()
    {
        _building = true;
        _kinds.Clear();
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
        _ => _localizer.Format("Movements_FilterSelected", ticked.Count.ToString("N0", _localizer.Culture)),
    };

    private MovementFilter BuildFilter() => new(
        _dates,
        SearchText,
        Enum.GetValues<MovementKind>().Where(kind => _kinds.Contains(KindWord(kind))).ToList(),
        _staff.ToList());

    /// <summary>
    /// Reads the first page the filters match (<paramref name="size"/> rows), then rebuilds the page of rows, the footer and the detail card.
    /// The KPI cards and the match count come from SQL aggregates that run off the UI thread and fill in when they are ready.
    /// </summary>
    private void Reload(int size = BatchSize)
    {
        _query = new MovementQuery(BuildFilter(), _sort, _sortDescending, KindsInReadingOrder());
        var page = _movements.GetPage(_query, null, 0, size);
        _next = page.Next;
        _hasMore = page.HasMore;
        _matches = null;

        KindLabel = FilterLabel(_kinds, "Movements_AllTypes");
        StaffLabel = FilterLabel(_staff, "Movements_AllStaff");
        SortLabel = SortOptions.First(option => option.Value == _sort.ToString()).Label;
        SortDirectionGlyph = _sortDescending ? "" : "";
        SortDirectionToolTip = _localizer[_sortDescending ? "Movements_SortDescending" : "Movements_SortAscending"];
        HasActiveFilters = _kinds.Count > 0 || _staff.Count > 0 || SearchText.Trim().Length > 0 || _dates != DefaultDates();
        ShowCost = RolePermissions.IsAllowed(_session.Role, Permission.SeeCostsAndMargins);
        CanExport = RolePermissions.IsAllowed(_session.Role, Permission.ExportCsv);

        HasDateFilter = _dates is not null;
        DateButtonText = _dates is { } dates
            ? _localizer.Format("Movements_DateLabel", _display.Date(dates.From), _display.Date(dates.To))
            : _localizer["Movements_AllDates"];

        var previouslySelected = Selected?.Id;
        _building = true;
        Rows.Clear();
        AddRows(page.Rows);
        IsEmpty = Rows.Count == 0;
        // The detail is open only after a click: it stays on the same movement when that one is still listed, otherwise it closes.
        Selected = previouslySelected is null ? null : Rows.FirstOrDefault(row => row.Id == previouslySelected);
        _building = false;
        UpdateFooter();

        ShowDetail(Selected);
        _ = RefreshFiguresAsync(_query.Filter);
    }

    /// <summary>The movement types in the order their words read in the current language, so the Type sort follows what the person sees.</summary>
    private List<MovementKind> KindsInReadingOrder() =>
        [.. Enum.GetValues<MovementKind>().OrderBy(KindWord, StringComparer.Create(Culture, ignoreCase: true))];

    /// <summary>
    /// KPI figures describe everything the filters match, not only the page on screen. They are aggregates in SQL (slower on the encrypted
    /// database), so they run on a worker; an answer that arrives after the filters moved on is dropped. Until the first answer the cards show a dash.
    /// </summary>
    private async Task RefreshFiguresAsync(MovementFilter filter)
    {
        var version = ++_figuresVersion;
        if (!_hasFigures)
        {
            MovementsText = UnitsInText = UnitsOutText = NetText = "—";
        }

        MovementFigures figures;
        try
        {
            figures = await Task.Run(() => _movements.GetFigures(filter));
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
        MovementsText = summary.Movements.ToString("N0", culture);
        UnitsInText = summary.UnitsIn.ToString("N0", culture);
        UnitsOutText = summary.UnitsOut.ToString("N0", culture);
        NetText = MovementRowViewModel.FormatQuantity(summary.Net, culture);
        _hasFigures = true;
        _matches = figures.Matches;
        UpdateFooter();
    }

    private void AddRows(IEnumerable<MovementRecord> movements)
    {
        foreach (var movement in movements)
        {
            Rows.Add(new MovementRowViewModel(movement, _localizer, Rows.Count % 2 == 1,
                _images.ThumbnailOfVariant(movement.ArticleId), _images.InitialOfVariant(movement.ArticleId)));
        }
    }

    private void UpdateFooter()
    {
        var culture = _localizer.Culture;
        FooterText = Rows.Count == 0
            ? _localizer["Movements_ShowingNone"]
            : _localizer.Format("Movements_Showing", Rows.Count.ToString("N0", culture), _matches?.ToString("N0", culture) ?? "…");
    }

    /// <summary>Whether more movements match than the table shows so far.</summary>
    public bool HasMore => _hasMore;

    /// <summary>Reads and adds the next batch of rows (called when the table is scrolled near its end).</summary>
    public void LoadMore()
    {
        if (!_hasMore)
        {
            return;
        }

        var page = _movements.GetPage(_query, _next, Rows.Count, BatchSize);
        _next = page.Next;
        _hasMore = page.HasMore;
        AddRows(page.Rows);
        IsEmpty = Rows.Count == 0;
        UpdateFooter();
    }

    private void ShowDetail(MovementRowViewModel? row)
    {
        HasSelection = row is not null;
        if (row is null)
        {
            return;
        }

        var movement = row.Movement;
        var culture = _localizer.Culture;
        DetailId = movement.Id;
        DetailKindText = row.KindText;
        DetailKindBadge = row.KindBadge;
        DetailDateText = row.DateText;
        DetailStaffText = _localizer.Format("Movements_StaffLine", row.StaffText);
        DetailLocationText = movement.Location.Length > 0 ? movement.Location : "—";
        DetailProductName = movement.ProductName;
        DetailVariantText = row.VariantText;
        DetailSkuText = movement.Sku;
        DetailColourHex = row.ColourHex;
        DetailHasSwatch = row.HasSwatch;
        DetailQuantityText = row.QuantityText;
        DetailIsIncoming = row.IsIncoming;
        DetailPriceText = CurrencyFormat.Amount(movement.UnitPrice, Currency, culture);
        DetailCostText = CurrencyFormat.Amount(movement.UnitCost, Currency, culture);
        DetailValueText = (movement.Value < 0 ? "−" : string.Empty) + CurrencyFormat.Amount(Math.Abs(movement.Value), Currency, culture);
        DetailReferenceText = row.ReferenceText;
        DetailHasReceipt = MovementKinds.HasReceipt(movement.Kind) && movement.ReceiptNumber.Length > 0;
        _detailProductId = _inventory.FindProductId(movement.ArticleId) ?? string.Empty;
        DetailHasProduct = _detailProductId.Length > 0;
        DetailNoteText = movement.Description;
        DetailHasNote = movement.Description.Length > 0;
    }

    /// <summary>A click on a row: opens its detail, updates it from another row, or closes it when that row is already open.</summary>
    public void ToggleRow(MovementRowViewModel row) => Selected = ReferenceEquals(Selected, row) ? null : row;

    /// <summary>Closes the floating detail and clears the row highlight.</summary>
    [RelayCommand]
    private void CloseDetail() => Selected = null;

    /// <summary>The detail's "View sale" button: opens the Sales page with this movement's receipt selected.</summary>
    [RelayCommand(CanExecute = nameof(CanViewSale))]
    private void ViewSale()
    {
        if (Selected is { } row && CanViewSale())
        {
            // Sales receipts are written "S-" + the number stored on the movement.
            var receipt = "S-" + row.Movement.ReceiptNumber;
            _globalSearch.Open(new SearchHit(SearchHitKind.Receipt, receipt, receipt, string.Empty, string.Empty, false));
        }
    }

    /// <summary>
    /// The detail's "View product" button (every type except a sale): opens Inventory filtered to this article's product with its detail card open.
    /// The page closes with the navigation.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanViewProduct))]
    private void ViewProduct()
    {
        if (CanViewProduct())
        {
            _globalSearch.Open(new SearchHit(SearchHitKind.Product, _detailProductId, string.Empty, string.Empty, string.Empty, false));
        }
    }

    private bool CanViewProduct() => Selected is not null && _detailProductId.Length > 0;

    /// <summary>
    /// A double click on a row goes straight to the record: a sale opens its sale in Sales, any other type opens its product in Inventory.
    /// A row with nowhere to go (its product is no longer listed) does nothing.
    /// </summary>
    public void OpenRecord(MovementRowViewModel row)
    {
        if (row.Movement.Kind == MovementKind.Sale && row.Movement.ReceiptNumber.Length > 0)
        {
            var receipt = "S-" + row.Movement.ReceiptNumber;
            _globalSearch.Open(new SearchHit(SearchHitKind.Receipt, receipt, receipt, string.Empty, string.Empty, false));
        }
        else if (row.Movement.Kind != MovementKind.Sale && _inventory.FindProductId(row.Movement.ArticleId) is { } productId)
        {
            _globalSearch.Open(new SearchHit(SearchHitKind.Product, productId, string.Empty, string.Empty, string.Empty, false));
        }
    }

    private bool CanViewSale() =>
        Selected is { } row && MovementKinds.HasReceipt(row.Movement.Kind) && row.Movement.ReceiptNumber.Length > 0;
}
