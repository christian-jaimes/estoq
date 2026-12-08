using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Roles;
using Estoq.Core.Stock;

namespace Estoq.App.ViewModels.StockAdjustments;

/// <summary>
/// State and rules of the Stock adjustments pop-up (F3, docs/features/stock-adjustments.md): one adjustment has one type
/// and reason, any number of scanned or searched items, and is applied in one go. A singleton, like the Add product form;
/// <see cref="Reset"/> starts a fresh adjustment each time the pop-up opens.
/// </summary>
public sealed partial class StockAdjustmentViewModel : ObservableObject
{
    private const int MaxSuggestions = 6;

    private readonly IProductImages _images;
    private readonly ICatalogService _catalog;

    private readonly IStockAdjustmentService _service;
    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;

    // The adjustment the confirmation is showing: built when it opens, written only when Confirm is pressed.
    private AdjustmentRequest? _pendingRequest;
    private AdjustmentType? _pendingType;
    private string _pendingReason = string.Empty;
    private bool _isSaving;

    public StockAdjustmentViewModel(IStockAdjustmentService service, ILocalizer localizer, ISessionService session, IProductImages images, ICatalogService catalog)
    {
        _images = images;
        _catalog = catalog;
        _service = service;
        _localizer = localizer;
        _session = session;

        foreach (var type in Enum.GetValues<AdjustmentType>())
        {
            Types.Add(new AdjustmentTypeChoiceViewModel(type, string.Empty));
        }

        _localizer.LanguageChanged += (_, _) => RefreshStrings();
        Reset();
    }

    /// <summary>Raised when the confirmation's Close button is pressed; the pop-up closes.</summary>
    public event EventHandler? CloseRequested;

    public ObservableCollection<AdjustmentTypeChoiceViewModel> Types { get; } = [];

    /// <summary>The items of the adjustment, in the order they were added.</summary>
    public ObservableCollection<AdjustmentRowViewModel> Rows { get; } = [];

    /// <summary>Matches shown under the search box while typing.</summary>
    public ObservableCollection<StockItem> Suggestions { get; } = [];

    /// <summary>The items the confirmation lists: the pending changes first, then what was written.</summary>
    public ObservableCollection<AppliedItemViewModel> CompletedItems { get; } = [];

    /// <summary>True while the confirmation overlay is showing, before and after the save.</summary>
    [ObservableProperty]
    public partial bool IsReviewOpen { get; set; }

    /// <summary>Where the confirmation is: reviewing the summary, the saved check, or done.</summary>
    [ObservableProperty]
    public partial AdjustmentConfirmPhase ConfirmPhase { get; set; } = AdjustmentConfirmPhase.Review;

    public bool IsReviewing => ConfirmPhase == AdjustmentConfirmPhase.Review;

    public bool IsSavedCheck => ConfirmPhase == AdjustmentConfirmPhase.Saved;

    public bool IsDone => ConfirmPhase == AdjustmentConfirmPhase.Done;

    /// <summary>True once the adjustment is written (check or done).</summary>
    public bool IsSaved => ConfirmPhase != AdjustmentConfirmPhase.Review;

    [ObservableProperty]
    public partial string ReviewTitle { get; set; } = string.Empty;

    partial void OnConfirmPhaseChanged(AdjustmentConfirmPhase value) => UpdatePhase();

    [ObservableProperty]
    public partial string DoneSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneIncreasesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneDecreasesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DoneNetText { get; set; } = string.Empty;

    /// <summary>Only managers and owners adjust stock (docs/product/roles-and-permissions.md).</summary>
    [ObservableProperty]
    public partial bool HasAccess { get; set; }

    [ObservableProperty]
    public partial AdjustmentTypeChoiceViewModel? SelectedType { get; set; }

    [ObservableProperty]
    public partial string Reference { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Notes { get; set; } = string.Empty;

    /// <summary>Message under the search box, for example when nothing matches.</summary>
    [ObservableProperty]
    public partial string ScanMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IncreasesText { get; set; } = "0";

    [ObservableProperty]
    public partial string DecreasesText { get; set; } = "0";

    [ObservableProperty]
    public partial string NetText { get; set; } = "0";

    [ObservableProperty]
    public partial bool CanApply { get; set; }

    public bool NoAccess => !HasAccess;

    public bool HasRows => Rows.Count > 0;

    public bool IsEmpty => Rows.Count == 0;

    public bool HasScanMessage => ScanMessage.Length > 0;

    private AdjustmentType? CurrentType => SelectedType?.Type;

    /// <summary>Starts a fresh, empty adjustment with the signed-in role's permissions.</summary>
    public void Reset()
    {
        IsReviewOpen = false;
        ConfirmPhase = AdjustmentConfirmPhase.Review;
        _pendingRequest = null;
        _pendingType = null;
        CompletedItems.Clear();
        Rows.Clear();
        Suggestions.Clear();
        Reference = string.Empty;
        Notes = string.Empty;
        ScanMessage = string.Empty;
        foreach (var type in Types)
        {
            type.IsSelected = false;
        }

        SelectedType = null;
        HasAccess = RolePermissions.IsAllowed(_session.Role, Permission.AdjustStock);
        RefreshStrings();
        Recalculate();
    }

    /// <summary>Chooses the adjustment type. Items already added are brought inside what the new type allows.</summary>
    public void SelectType(AdjustmentTypeChoiceViewModel choice)
    {
        foreach (var type in Types)
        {
            type.IsSelected = ReferenceEquals(type, choice);
        }

        SelectedType = choice;
        foreach (var row in Rows)
        {
            row.Reclamp();
        }

        RefreshStrings();
        Recalculate();
    }

    /// <summary>Fills the suggestions for the text typed in the search box.</summary>
    public void UpdateSuggestions(string text)
    {
        ScanMessage = string.Empty;
        Suggestions.SyncWith(_service.Search(text, MaxSuggestions).Select(WithPicture).ToList());
    }

    /// <summary>The picture (or first letter) and colour dot shown beside a search result, as in the point of sale.</summary>
    private StockItem WithPicture(StockItem item) => item with
    {
        Hex = _catalog.Colours.FirstOrDefault(c => string.Equals(c.Key, item.Colour, StringComparison.OrdinalIgnoreCase))?.Hex,
        ThumbnailFile = _images.ThumbnailOfVariant(item.ArticleId),
        Initial = _images.InitialOfVariant(item.ArticleId),
    };

    /// <summary>Adds the item a scanned code or typed text matches. Returns false when nothing matches.</summary>
    public bool AddByQuery(string text, bool exactOnly = false)
    {
        var query = text.Trim();
        if (query.Length == 0)
        {
            return false;
        }

        var item = _service.FindByCode(query) ?? (exactOnly ? null : _service.Search(query, 1).FirstOrDefault());
        if (item is null)
        {
            ScanMessage = _localizer.Format("Adjust_NoMatch", query);
            return false;
        }

        return AddItem(item);
    }

    /// <summary>Adds one item, starting at its current stock. An item already in the list is not added twice.</summary>
    public bool AddItem(StockItem item)
    {
        ScanMessage = string.Empty;
        Suggestions.Clear();
        if (Rows.Any(row => string.Equals(row.Item.ArticleId, item.ArticleId, StringComparison.OrdinalIgnoreCase)))
        {
            ScanMessage = _localizer.Format("Adjust_AlreadyAdded", item.Name);
            return false;
        }

        Rows.Add(new AdjustmentRowViewModel(WithPicture(item), () => CurrentType, RemoveRow, Recalculate, _localizer));
        Recalculate();
        return true;
    }

    partial void OnScanMessageChanged(string value) => OnPropertyChanged(nameof(HasScanMessage));

    partial void OnHasAccessChanged(bool value)
    {
        OnPropertyChanged(nameof(NoAccess));
        Recalculate();
    }

    /// <summary>Step 1: opens the confirmation with the summary of what will change. Nothing is saved yet.</summary>
    [RelayCommand]
    private void Review()
    {
        if (!CanApply || CurrentType is not { } type)
        {
            return;
        }

        var reason = StockAdjustmentRules.Reasons(type)[0];
        _pendingType = type;
        _pendingReason = reason;
        _pendingRequest = new AdjustmentRequest(
            type,
            reason,
            Reference.Trim(),
            Notes.Trim(),
            Rows.Select(row => new AdjustmentItem(row.Item.ArticleId, row.Counted)).ToList());
        ShowLines(Rows.Where(row => row.Difference != 0).Select(row => (row.Item, row.Current, row.Counted)), type, reason);
        ConfirmPhase = AdjustmentConfirmPhase.Review;
        UpdatePhase();
        IsReviewOpen = true;
    }

    /// <summary>Back from the confirmation to the form; everything entered is kept.</summary>
    [RelayCommand]
    private void CancelReview()
    {
        if (ConfirmPhase == AdjustmentConfirmPhase.Review)
        {
            IsReviewOpen = false;
        }
    }

    /// <summary>
    /// Esc: steps back from the confirmation to the form (true), or does nothing and lets the pop-up close (false),
    /// for example once the adjustment is saved.
    /// </summary>
    public bool TryStepBack()
    {
        if (IsReviewOpen && ConfirmPhase == AdjustmentConfirmPhase.Review)
        {
            IsReviewOpen = false;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Step 2: writes the adjustment, shows a check, then switches the buttons to "New adjustment" and Close.
    /// </summary>
    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (!IsReviewOpen || ConfirmPhase != AdjustmentConfirmPhase.Review || _isSaving
            || _pendingRequest is not { } request || _pendingType is not { } type)
        {
            return;
        }

        _isSaving = true;
        try
        {
            var receipt = _service.Apply(request);
            ShowLines(receipt.Items.Select(line => (line.Item, line.Previous, line.NewStock)), type, _pendingReason);
            ConfirmPhase = AdjustmentConfirmPhase.Saved;
            UserFeedback.Success("Toast_AdjustmentApplied", receipt.Items.Count > 0 ? receipt.Items[0].MovementId.Length > 0
                    ? new NotificationTarget(NotificationTargetKind.Movement, receipt.Items[0].MovementId)
                    : new NotificationTarget(NotificationTargetKind.Article, receipt.Items[0].Item.ArticleId) : null,
                receipt.Items.Count > 0 ? receipt.Items[0].Item.Name + (receipt.Items.Count > 1 ? $" +{receipt.Items.Count - 1}" : string.Empty) : string.Empty);
        }
        finally
        {
            _isSaving = false;
        }

        // Hold the check so the user sees the save succeeded, then morph into the next actions.
        await Task.Delay(700);
        if (ConfirmPhase != AdjustmentConfirmPhase.Saved)
        {
            return;
        }

        ConfirmPhase = AdjustmentConfirmPhase.Done;
    }

    /// <summary>Leaves the confirmation and starts a fresh adjustment; the pop-up stays open.</summary>
    [RelayCommand]
    private void NewAdjustment() => Reset();

    /// <summary>Closes the confirmation and the pop-up.</summary>
    [RelayCommand]
    private void Done() => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void UpdatePhase()
    {
        OnPropertyChanged(nameof(IsReviewing));
        OnPropertyChanged(nameof(IsSavedCheck));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsSaved));
        ReviewTitle = _localizer[IsReviewing ? "Adjust_ReviewTitle" : "Adjust_DoneTitle"];
    }

    /// <summary>Fills the confirmation table and totals from the items (before the save: the pending changes; after it: what was written).</summary>
    private void ShowLines(IEnumerable<(StockItem Item, int Previous, int NewStock)> lines, AdjustmentType type, string reason)
    {
        var list = lines.ToList();
        CompletedItems.Clear();
        foreach (var (item, previous, newStock) in list)
        {
            var difference = newStock - previous;
            CompletedItems.Add(new AppliedItemViewModel(
                item.Name,
                item.DetailText,
                previous.ToString("N0", _localizer.Culture),
                Signed(difference),
                newStock.ToString("N0", _localizer.Culture),
                difference > 0,
                CompletedItems.Count % 2 == 1));
        }

        var summary = StockAdjustmentRules.Summarize(list.Select(line => new AdjustmentLine(line.Previous, line.NewStock)));
        DoneSubtitle = $"{_localizer[$"Adjust_Type_{type}"]} · {_localizer[$"Adjust_Reason_{reason}"]}";
        DoneIncreasesText = Signed(summary.Increases);
        DoneDecreasesText = Signed(-summary.Decreases);
        DoneNetText = Signed(summary.Net);
    }

    private void RemoveRow(AdjustmentRowViewModel row)
    {
        Rows.Remove(row);
        Recalculate();
    }

    private void RefreshStrings()
    {
        UpdatePhase();
        foreach (var type in Types)
        {
            type.Name = _localizer[$"Adjust_Type_{type.Type}"];
        }

        foreach (var row in Rows)
        {
            row.RefreshStrings();
        }

        Recalculate();
    }

    /// <summary>Recomputes the summary, the row banding and whether Apply is available.</summary>
    private void Recalculate()
    {
        for (var index = 0; index < Rows.Count; index++)
        {
            Rows[index].IsAlternateRow = index % 2 == 1;
        }

        var lines = Rows.Select(row => new AdjustmentLine(row.Current, row.Counted)).ToList();
        var summary = StockAdjustmentRules.Summarize(lines);
        IncreasesText = Signed(summary.Increases);
        DecreasesText = Signed(-summary.Decreases);
        NetText = Signed(summary.Net);

        var validation = StockAdjustmentRules.Validate(lines);
        CanApply = HasAccess && SelectedType is not null && validation == AdjustmentValidation.None;

        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private string Signed(int value) => value.ToString("+#,0;−#,0;0", _localizer.Culture);
}

/// <summary>Stages of the Stock adjustments confirmation buttons.</summary>
public enum AdjustmentConfirmPhase
{
    /// <summary>Summary shown; Confirm and Cancel.</summary>
    Review,

    /// <summary>Adjustment saved; the Confirm button shows a check.</summary>
    Saved,

    /// <summary>"New adjustment" and Close.</summary>
    Done,
}
