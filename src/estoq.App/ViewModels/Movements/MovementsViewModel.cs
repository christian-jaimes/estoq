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

namespace Estoq.App.ViewModels.Movements;

/// <summary>
/// State of the Movements page (docs/features/movements.md): KPI cards, filters, the table (rows load on scroll) and the floating movement detail.
/// All filtering, sorting and figures come from <c>Estoq.Core.Movements</c>; this class formats them and wires the buttons.
/// </summary>
public sealed partial class MovementsViewModel : ObservableObject, IDisposable
{
    /// <summary>Rows added each time the table is scrolled near its end (no pager).</summary>
    public const int BatchSize = 25;

    private readonly IMovementsService _movements;
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _display;
    private readonly ICsvExportService _exporter;
    private readonly IMovementNavigator _navigator;
    private readonly IGlobalSearchService _globalSearch;
    private readonly IInventoryService _inventory;
    private string _detailProductId = string.Empty;

    private IReadOnlyList<MovementRecord> _filtered = [];
    private DateRange? _dates;
    private int _shown = BatchSize;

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
        ICsvExportService exporter)
    {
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

    /// <summary>True when the open movement is not a sale and its product is still listed in Inventory, so "View product" is offered.</summary>
    [ObservableProperty]
    public partial bool DetailHasProduct { get; set; }

    public void Dispose()
    {
        _localizer.LanguageChanged -= OnLanguageChanged;
        _display.Changed -= OnDisplayChanged;
        _navigator.TargetRequested -= OnTargetRequested;
    }

    /// <summary>Writes exactly the filtered table (every page, not only the rows loaded) to a CSV file of the user's choice.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (!CanExport || _filtered.Count == 0)
        {
            return;
        }

        // Dates are ISO and numbers culture-free so the file reads the same in any spreadsheet (like the sales export).
        var invariant = CultureInfo.InvariantCulture;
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
        if (ShowCost)
        {
            headers.Add(_localizer["Movements_UnitCost"]);
        }

        headers.Add(_localizer["Movements_Value"]);
        headers.Add(_localizer["Movements_Reference"]);
        headers.Add(_localizer["Movements_Note"]);

        var rows = _filtered.Select(movement =>
        {
            var cells = new List<string>
            {
                movement.Id,
                movement.At.ToString("yyyy-MM-dd HH:mm", invariant),
                MovementRowViewModel.KindWord(movement.Kind, _localizer),
                movement.ProductName,
                movement.Sku,
                movement.Size ?? string.Empty,
                movement.Colour ?? string.Empty,
                movement.Staff,
                movement.Location,
                movement.Quantity.ToString(invariant),
                movement.UnitPrice.ToString("0.00", invariant),
            };
            if (ShowCost)
            {
                cells.Add(movement.UnitCost.ToString("0.00", invariant));
            }

            cells.Add(movement.Value.ToString("0.00", invariant));
            cells.Add(movement.ReceiptNumber);
            cells.Add(movement.Description);
            return (IReadOnlyList<string>)cells;
        }).ToList();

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
    /// A movement chosen from elsewhere (a notification): clears the filters so nothing hides it, loads rows until it is listed, then
    /// selects it, which opens its detail. An id that is not listed is ignored. A product chosen from Inventory's History tab clears
    /// the filters and searches for that product's name instead, so only its movements are listed.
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
        _shown = BatchSize;
        Reload();

        if (id is null)
        {
            return;
        }

        var index = 0;
        while (index < _filtered.Count && !string.Equals(_filtered[index].Id, id, StringComparison.OrdinalIgnoreCase))
        {
            index++;
        }

        if (index >= _filtered.Count)
        {
            return;
        }

        var reveal = MovementsHistory.RowsToReveal(index, _shown, BatchSize);
        if (reveal != _shown)
        {
            _shown = reveal;
            Reload();
        }

        Selected = Rows.FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase));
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
    private void OnDisplayChanged(object? sender, EventArgs e) => Reload();

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        // Type ticks are held as words of the old language; staff names are the same in every language.
        _kinds.Clear();
        Reload();
    }

    private void OnFilterChanged()
    {
        if (_building)
        {
            return;
        }

        _shown = BatchSize;
        Reload();
    }

    /// <summary>Applies the range chosen in the date picker (null = all dates).</summary>
    public void ApplyDates(DateRange? range)
    {
        _dates = range;
        _shown = BatchSize;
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

        _dates = null;
        _shown = BatchSize;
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

    /// <summary>Applies the filters, then rebuilds the KPIs, the page of rows, the footer and the detail card.</summary>
    private void Reload()
    {
        var culture = _localizer.Culture;
        _filtered = MovementsHistory.Sort(
            MovementsHistory.Apply(_movements.GetMovements(), BuildFilter()),
            _sort,
            _sortDescending,
            KindWord);

        KindLabel = FilterLabel(_kinds, "Movements_AllTypes");
        StaffLabel = FilterLabel(_staff, "Movements_AllStaff");
        SortLabel = SortOptions.First(option => option.Value == _sort.ToString()).Label;
        SortDirectionGlyph = _sortDescending ? "" : "";
        SortDirectionToolTip = _localizer[_sortDescending ? "Movements_SortDescending" : "Movements_SortAscending"];
        HasActiveFilters = _kinds.Count > 0 || _staff.Count > 0 || SearchText.Trim().Length > 0 || _dates is not null;
        ShowCost = RolePermissions.IsAllowed(_session.Role, Permission.SeeCostsAndMargins);
        CanExport = RolePermissions.IsAllowed(_session.Role, Permission.ExportCsv);

        var summary = MovementSummary.Of(_filtered);
        MovementsText = summary.Movements.ToString("N0", culture);
        UnitsInText = summary.UnitsIn.ToString("N0", culture);
        UnitsOutText = summary.UnitsOut.ToString("N0", culture);
        NetText = MovementRowViewModel.FormatQuantity(summary.Net, culture);

        HasDateFilter = _dates is not null;
        DateButtonText = _dates is { } dates
            ? _localizer.Format("Movements_DateLabel", _display.Date(dates.From), _display.Date(dates.To))
            : _localizer["Movements_AllDates"];

        var previouslySelected = Selected?.Id;
        _building = true;
        Rows.Clear();
        AddRows(0, Math.Min(_shown, _filtered.Count));
        IsEmpty = Rows.Count == 0;
        // The detail is open only after a click: it stays on the same movement when that one is still listed, otherwise it closes.
        Selected = previouslySelected is null ? null : Rows.FirstOrDefault(row => row.Id == previouslySelected);
        _building = false;
        UpdateFooter();

        ShowDetail(Selected);
    }

    private void AddRows(int from, int to)
    {
        for (var index = from; index < to; index++)
        {
            Rows.Add(new MovementRowViewModel(_filtered[index], _localizer, Rows.Count % 2 == 1));
        }
    }

    private void UpdateFooter()
    {
        var culture = _localizer.Culture;
        FooterText = _filtered.Count == 0
            ? _localizer["Movements_ShowingNone"]
            : _localizer.Format("Movements_Showing", Rows.Count.ToString("N0", culture), _filtered.Count.ToString("N0", culture));
    }

    /// <summary>Whether more movements match than the table shows so far.</summary>
    public bool HasMore => Rows.Count < _filtered.Count;

    /// <summary>Adds the next batch of rows (called when the table is scrolled near its end).</summary>
    public void LoadMore()
    {
        if (!HasMore)
        {
            return;
        }

        var from = Rows.Count;
        _shown = Math.Min(from + BatchSize, _filtered.Count);
        AddRows(from, _shown);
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
        _detailProductId = movement.Kind == MovementKind.Sale ? string.Empty : _inventory.FindProductId(movement.ArticleId) ?? string.Empty;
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
