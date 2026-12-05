using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Feedback;
using Estoq.Core.MasterData;
using Estoq.UseCases.Security;

namespace Estoq.App.ViewModels.MasterData;

/// <summary>One label and value line of the detail card.</summary>
public sealed record MasterDetailLine(string Label, string Value);

/// <summary>
/// State of the Master data page (docs/features/master-data.md): the five selector bands, the filter bar, the table of the selected kind
/// (rows load on scroll) and the floating detail card. Adding and editing go through <see cref="MasterEditorViewModel"/>.
/// </summary>
public sealed partial class MasterDataViewModel : ObservableObject, IScreenReset
{
    /// <summary>Rows added each time the table is scrolled near its end (no pager).</summary>
    public const int BatchSize = 25;

    private readonly IMasterDataService _service;
    private readonly ILocalizer _localizer;
    private readonly MasterEditorViewModel _editor;

    private MasterKind _kind = MasterKind.ProductTypes;
    private MasterStatus _status = MasterStatus.All;
    private MasterSort _sort = MasterSort.Name;
    private bool _descending;
    private readonly HashSet<string> _parentNames = [];
    private IReadOnlyList<MasterChoice> _parentChoices = [];
    private MasterQuery _query = new(MasterKind.ProductTypes);
    private bool _hasMore;
    private int? _matches;

    // True while the view model changes its own bound state, so those changes are not mistaken for something the user did.
    private bool _building;

    public MasterDataViewModel(IMasterDataService service, ILocalizer localizer, MasterEditorViewModel editor)
    {
        _service = service;
        _localizer = localizer;
        _editor = editor;
        Bands =
        [
            new MasterBandViewModel(MasterKind.ProductTypes, localizer),
            new MasterBandViewModel(MasterKind.Brands, localizer),
            new MasterBandViewModel(MasterKind.Categories, localizer),
            new MasterBandViewModel(MasterKind.Colors, localizer),
            new MasterBandViewModel(MasterKind.Sizes, localizer),
        ];
        Bands[0].IsSelected = true;
        Layout.Apply(_kind, localizer);

        _localizer.LanguageChanged += (_, _) => { if (_loaded) { Reload(KeepDepth); } };
        _editor.Saved += OnSaved;
        _service.Changed += (_, _) => RefreshCounts();
    }

    private bool _loaded;

    public ObservableCollection<MasterBandViewModel> Bands { get; }

    public ObservableCollection<MasterRowViewModel> Rows { get; } = [];

    public ObservableCollection<MasterDetailLine> DetailLines { get; } = [];

    public MasterLayout Layout { get; } = new();

    public MasterEditorViewModel Editor => _editor;

    public bool HasMore => _hasMore;

    /// <summary>Reads the counts and the first page. The page calls it when it opens, behind its skeleton.</summary>
    public void Load()
    {
        _loaded = true;
        RefreshCounts();
        Reload();
    }

    // Header

    [ObservableProperty]
    public partial string AddText { get; set; } = string.Empty;

    // Filters

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SortLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SortDirectionGlyph { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SortDirectionToolTip { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ParentFilterLabel { get; set; } = string.Empty;

    /// <summary>Sizes can be filtered by product type.</summary>
    [ObservableProperty]
    public partial bool ShowParentFilter { get; set; }

    [ObservableProperty]
    public partial bool HasActiveFilters { get; set; }

    // Table

    [ObservableProperty]
    public partial MasterRowViewModel? Selected { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial string FooterText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EmptyGlyph { get; set; } = string.Empty;

    // Detail (HasSelection is true while it is open)

    [ObservableProperty]
    public partial bool HasSelection { get; set; }

    [ObservableProperty]
    public partial string DetailName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailKindText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailStatusKind { get; set; } = "neutral";

    [ObservableProperty]
    public partial string DetailStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DetailHasSwatch { get; set; }

    [ObservableProperty]
    public partial string DetailUsageText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailToggleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DetailCanRemove { get; set; }

    [ObservableProperty]
    public partial string DetailRemoveToolTip { get; set; } = string.Empty;

    public string DetailRenameNote => _localizer["MasterData_RenameNote"];

    public string DetailSwitchOffNote => _localizer["MasterData_SwitchOffNote"];

    // Bands

    [RelayCommand]
    private void SelectBand(MasterBandViewModel? band)
    {
        if (band is not null)
        {
            SelectKind(band.Kind);
        }
    }

    /// <summary>Shows another kind: its columns, its own filters (cleared) and its first page.</summary>
    public void SelectKind(MasterKind kind)
    {
        if (kind == _kind)
        {
            return;
        }

        _kind = kind;
        foreach (var band in Bands)
        {
            band.IsSelected = band.Kind == kind;
        }

        _building = true;
        SearchText = string.Empty;
        _building = false;
        _status = MasterStatus.All;
        _parentNames.Clear();
        _descending = false;
        _sort = DefaultSort(kind);
        Selected = null;
        Reload();
    }

    private static MasterSort DefaultSort(MasterKind kind) => kind == MasterKind.Sizes ? MasterSort.Order : MasterSort.Name;

    private void RefreshCounts()
    {
        var counts = Guarded(() => _service.ActiveCounts());
        foreach (var band in Bands)
        {
            if (counts is not null && counts.TryGetValue(band.Kind, out var count))
            {
                band.SetCount(count);
            }
        }
    }

    // Filters

    partial void OnSearchTextChanged(string value) => OnFilterChanged();

    private void OnFilterChanged()
    {
        if (!_building)
        {
            Reload();
        }
    }

    public IReadOnlyList<FilterOption> StatusOptions =>
    [
        new FilterOption(nameof(MasterStatus.All), _localizer["MasterData_AllStatuses"]),
        new FilterOption(nameof(MasterStatus.Active), _localizer["Status_Active"]),
        new FilterOption(nameof(MasterStatus.Inactive), _localizer["Status_Inactive"]),
    ];

    public string SelectedStatus => _status.ToString();

    public void SelectStatus(string? value)
    {
        _status = Enum.TryParse<MasterStatus>(value, out var parsed) ? parsed : MasterStatus.All;
        OnFilterChanged();
    }

    public IReadOnlyList<FilterOption> SortOptions
    {
        get
        {
            var options = new List<FilterOption>
            {
                new(nameof(MasterSort.Name), _localizer["MasterData_SortName"]),
                new(nameof(MasterSort.Linked), _localizer["MasterData_SortLinked"]),
                new(nameof(MasterSort.Status), _localizer["MasterData_SortStatus"]),
            };
            if (_kind == MasterKind.Sizes)
            {
                options.Insert(0, new FilterOption(nameof(MasterSort.Order), _localizer["MasterData_SortOrder"]));
            }

            return options;
        }
    }

    public string SelectedSort => _sort.ToString();

    public void SelectSort(string? value)
    {
        _sort = Enum.TryParse<MasterSort>(value, out var parsed) ? parsed : DefaultSort(_kind);
        OnFilterChanged();
    }

    [RelayCommand]
    private void ToggleSortDirection()
    {
        _descending = !_descending;
        OnFilterChanged();
    }

    /// <summary>The product type names of the sizes filter, and the ticked ones.</summary>
    public IReadOnlyList<string> ParentValues => [.. _parentChoices.Select(choice => choice.Name)];

    public ISet<string> SelectedParents => _parentNames;

    public void FiltersChanged() => OnFilterChanged();

    [RelayCommand]
    private void ClearFilters()
    {
        _building = true;
        SearchText = string.Empty;
        _building = false;
        _status = MasterStatus.All;
        _parentNames.Clear();
        Reload();
    }

    // Table

    private int KeepDepth => Math.Max(BatchSize, Rows.Count);

    private MasterQuery BuildQuery()
    {
        var ids = _parentChoices.Where(choice => _parentNames.Contains(choice.Name)).Select(choice => choice.Id).ToList();
        return new MasterQuery(_kind, SearchText, _status, _sort, _descending, ids.Count == 0 ? null : ids);
    }

    private T? Guarded<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (PermissionDeniedException)
        {
            UserFeedback.Error("MasterData_Err_Denied");
            return default;
        }
    }

    /// <summary>Reads the first <paramref name="size"/> rows the filters match, then rebuilds the rows, the footer and the detail card.</summary>
    private void Reload(int size = BatchSize)
    {
        _query = BuildQuery();
        var page = Guarded(() => _service.GetPage(_query, 0, size)) ?? new MasterPage([], false);
        _hasMore = page.HasMore;
        _matches = Guarded(() => _service.Count(_query));
        _parentChoices = _kind == MasterKind.Sizes ? Guarded(() => _service.ProductTypeChoices()) ?? [] : [];

        Layout.Apply(_kind, _localizer);
        Layout.ShowOrder = _kind == MasterKind.Sizes && _sort == MasterSort.Order && !_descending;
        var key = MasterKeys.Of(_kind);
        AddText = _localizer["MasterData_Add_" + key];
        EmptyGlyph = MasterKeys.Glyph(_kind);
        StatusLabel = _status == MasterStatus.All ? _localizer["MasterData_AllStatuses"] : _localizer[_status == MasterStatus.Active ? "Status_Active" : "Status_Inactive"];
        SortLabel = SortOptions.FirstOrDefault(option => option.Value == _sort.ToString())?.Label ?? SortOptions[0].Label;
        SortDirectionGlyph = _descending ? "" : "";
        SortDirectionToolTip = _localizer[_descending ? "Movements_SortDescending" : "Movements_SortAscending"];
        ShowParentFilter = _kind == MasterKind.Sizes;
        ParentFilterLabel = _parentNames.Count switch
        {
            0 => _localizer["MasterData_AllProductTypes"],
            1 => _parentNames.First(),
            _ => _localizer.Format("MasterData_FilterSelected", _parentNames.Count.ToString("N0", _localizer.Culture)),
        };
        HasActiveFilters = _status != MasterStatus.All || _parentNames.Count > 0 || SearchText.Trim().Length > 0;
        foreach (var band in Bands)
        {
            band.RefreshStrings();
        }

        var previous = Selected?.Id;
        _building = true;
        Rows.Clear();
        AddRows(page.Rows);
        IsEmpty = Rows.Count == 0;
        // The detail stays on the same record when it is still listed, otherwise it closes.
        Selected = previous is null ? null : Rows.FirstOrDefault(row => row.Id == previous);
        _building = false;
        UpdateFooter();
        ShowDetail(Selected);
        RefreshMoveState();
    }

    private void AddRows(IEnumerable<MasterRecord> records)
    {
        foreach (var record in records)
        {
            Rows.Add(new MasterRowViewModel(record, Layout, _localizer, Rows.Count % 2 == 1));
        }
    }

    /// <summary>Reads and adds the next batch of rows (called when the table is scrolled near its end).</summary>
    public void LoadMore()
    {
        if (!_hasMore)
        {
            return;
        }

        var page = Guarded(() => _service.GetPage(_query, Rows.Count, BatchSize));
        if (page is null)
        {
            _hasMore = false;
            return;
        }

        _hasMore = page.HasMore;
        AddRows(page.Rows);
        IsEmpty = Rows.Count == 0;
        UpdateFooter();
        RefreshMoveState();
    }

    private void UpdateFooter()
    {
        var culture = _localizer.Culture;
        FooterText = Rows.Count == 0
            ? _localizer["MasterData_ShowingNone"]
            : _localizer.Format("MasterData_Showing", Rows.Count.ToString("N0", culture), _matches?.ToString("N0", culture) ?? "…");
    }

    /// <summary>An arrow is on while a neighbour of the same product type lies in that direction (the last loaded row may still have one on the next page).</summary>
    private void RefreshMoveState()
    {
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            row.CanMoveUp = i > 0 && Rows[i - 1].Record.ParentId == row.Record.ParentId;
            row.CanMoveDown = i < Rows.Count - 1 ? Rows[i + 1].Record.ParentId == row.Record.ParentId : _hasMore;
        }
    }

    // Selection and detail

    partial void OnSelectedChanged(MasterRowViewModel? oldValue, MasterRowViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }

        if (!_building)
        {
            ShowDetail(newValue);
        }
    }

    /// <summary>A click on a row: opens its detail, updates it from another row, or closes it when that row is already open.</summary>
    public void ToggleRow(MasterRowViewModel row) => Selected = ReferenceEquals(Selected, row) ? null : row;

    [RelayCommand]
    private void CloseDetail() => Selected = null;

    private void ShowDetail(MasterRowViewModel? row)
    {
        HasSelection = row is not null;
        DetailLines.Clear();
        if (row is null)
        {
            return;
        }

        var record = row.Record;
        DetailName = record.Name;
        DetailKindText = _localizer["MasterData_Band_" + MasterKeys.Of(record.Kind)];
        DetailStatusKind = row.StatusKind;
        DetailStatusText = row.StatusText;
        DetailHex = row.Hex;
        DetailHasSwatch = row.HasSwatch;
        DetailUsageText = MasterKeys.Usage(record, _localizer);
        DetailToggleText = _localizer[record.IsActive ? "MasterData_SwitchOff" : "MasterData_SwitchOn"];
        DetailCanRemove = record.CanRemove;
        DetailRemoveToolTip = row.RemoveToolTip;

        void Line(string key, string value) => DetailLines.Add(new MasterDetailLine(_localizer["MasterData_Col_" + key], value.Length > 0 ? value : "—"));
        switch (record.Kind)
        {
            case MasterKind.ProductTypes:
                Line("Code", record.Code);
                Line("Department", record.Text1);
                Line("Description", record.Text2);
                Line("DefaultCategory", record.ParentName);
                Line("RequiresSize", _localizer[record.Flag ? "MasterData_Yes" : "MasterData_No"]);
                break;
            case MasterKind.Brands:
                Line("Code", record.Code);
                Line("Country", record.Text1);
                Line("PriceTier", record.Text2);
                Line("Supplier", record.Text3);
                Line("Website", record.Text4);
                break;
            case MasterKind.Categories:
                Line("Slug", record.Text1);
                Line("Description", record.Text2);
                break;
            case MasterKind.Colors:
                Line("Code", record.Code);
                Line("Hex", record.Text1);
                Line("Family", record.Text2);
                Line("Finish", record.Text3);
                break;
            default:
                Line("ProductType", record.ParentName);
                Line("Code", record.Code);
                Line("Description", record.Text1);
                Line("Order", record.SortOrder.ToString("N0", _localizer.Culture));
                break;
        }
    }

    // Actions

    [RelayCommand]
    private void Add() => _editor.OpenNew(_kind);

    /// <summary>A double click on a row (or the detail's Edit button): opens the edit pop-up and closes the detail.</summary>
    public void EditRow(MasterRowViewModel row)
    {
        Selected = null;
        _editor.OpenEdit(row.Record);
    }

    [RelayCommand]
    private void EditSelected()
    {
        if (Selected is { } row)
        {
            EditRow(row);
        }
    }

    /// <summary>Switches the selected record on or off (it stays in the table, and old products keep it).</summary>
    [RelayCommand]
    private void ToggleSelectedActive()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var draft = MasterDraft.From(row.Record) with { IsActive = !row.Record.IsActive };
        var result = Guarded(() => _service.Save(draft));
        if (result is null)
        {
            return;
        }

        if (!result.IsOk)
        {
            UserFeedback.Error(ErrorKey(result.Error));
            return;
        }

        UserFeedback.Show(ToastKind.Success, _localizer.Format(draft.IsActive ? "Toast_MasterOn" : "Toast_MasterOff", row.Name));
        Reload(KeepDepth);
    }

    /// <summary>Deletes a record nothing uses. The page asks the person to confirm first; a record in use is refused here as well.</summary>
    public void Remove(MasterRowViewModel row)
    {
        var error = Guarded(() => (MasterError?)_service.Remove(row.Record.Kind, row.Id));
        if (error is null)
        {
            return;
        }

        if (error != MasterError.None)
        {
            UserFeedback.Error(ErrorKey(error.Value));
            Reload(KeepDepth);
            return;
        }

        UserFeedback.Show(ToastKind.Success, _localizer.Format("Toast_MasterDeleted", row.Name));
        Selected = null;
        Reload(KeepDepth);
    }

    /// <summary>Moves a size one place up (-1) or down (+1) within its product type.</summary>
    public void MoveSize(MasterRowViewModel row, int direction)
    {
        var moved = Guarded(() => _service.MoveSize(row.Id, direction));
        if (moved)
        {
            UserFeedback.Success("Toast_MasterOrder");
            Reload(KeepDepth);
        }
    }

    private static string ErrorKey(MasterError error) => error switch
    {
        MasterError.InUse => "MasterData_Err_InUse",
        MasterError.NotFound => "MasterData_Err_NotFound",
        _ => "MasterData_Err_Denied",
    };

    public string DeleteTitle(MasterRowViewModel row) => _localizer.Format("MasterData_DeleteTitle", row.Name);

    public string DeleteBody => _localizer["MasterData_DeleteBody"];

    public string DeleteLabel => _localizer["MasterData_Delete"];

    public string CancelLabel => _localizer["MasterData_Cancel"];

    private void OnSaved(object? sender, MasterSavedEventArgs e)
    {
        RefreshCounts();
        if (e.Kind != _kind)
        {
            SelectKind(e.Kind);
            return;
        }

        Reload(KeepDepth);
    }

    public void ResetForSignOut()
    {
        _loaded = false;
        _building = true;
        SearchText = string.Empty;
        Selected = null;
        _building = false;
        _kind = MasterKind.ProductTypes;
        _status = MasterStatus.All;
        _sort = MasterSort.Name;
        _descending = false;
        _parentNames.Clear();
        _parentChoices = [];
        foreach (var band in Bands)
        {
            band.IsSelected = band.Kind == _kind;
            band.CountText = "—";
        }

        Rows.Clear();
        DetailLines.Clear();
        HasSelection = false;
        IsEmpty = false;
        Layout.Apply(_kind, _localizer);
    }
}
