using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Labels;
using Estoq.Core.Products;
using Estoq.Core.Roles;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.ViewModels.AddProduct;

/// <summary>
/// State and rules of the Add product pop-up (F2, docs/features/add-product.md), the legacy flow: the owner picks master
/// data and types a model label; the name, variants, SKUs and internal barcodes are built from it by <c>estoq.Core</c>.
/// A singleton, like the wizard steps; <see cref="Reset"/> starts a fresh form each time the pop-up opens.
/// </summary>
public sealed partial class AddProductViewModel : ObservableObject
{
    private const int MaxImages = ProductImageRules.MaxImages;

    private readonly ICatalogService _catalog;
    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;
    private readonly ILogoPickerService _imagePicker;

    private readonly Dictionary<string, VariantRowViewModel> _rows = [];
    private readonly HashSet<string> _removed = [];

    // Edit mode: the product's existing variants (never regenerated), the ones the user removed with the trash button,
    // and the sizes and colours the product already had (only a newly ticked size or colour adds variants).
    private readonly List<VariantRowViewModel> _existingRows = [];
    private readonly HashSet<string> _trashed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _editBaseSizes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _editBaseColours = new(StringComparer.Ordinal);
    private bool _loading;
    private bool _touched;
    private string _sizesFor = string.Empty;
    private InventoryProduct? _pendingEdit;
    private string _editBrand = string.Empty;
    private string _editType = string.Empty;
    private string _editModel = string.Empty;
    private InventoryProduct? _editOriginal;

    // Edit mode: the pictures the product had when the pop-up opened, so image changes can be listed and saved. Stored pictures whose file could not be
    // shown stay in the product (they are sent back as kept) rather than being deleted because the preview failed.
    private readonly List<string> _storedImageIds = [];
    private readonly List<string> _unshownStoredIds = [];
    private string? _storedMainImageId;
    private readonly Dictionary<string, string?> _storedLinks = [];
    private bool _storedImagesLoaded;
    private decimal _editSelling;
    private decimal _editCost;
    private readonly Dictionary<string, string> _editArticleIds = new(StringComparer.OrdinalIgnoreCase);

    private readonly IProductImages _productImages;
    private readonly ILabelService _labels;
    private readonly IInventoryService _inventory;

    // The stickers of the products just added, for the automatic print and for Print labels on the confirmation.
    private List<LabelJob> _doneLabels = [];

    public AddProductViewModel(ICatalogService catalog, ILocalizer localizer, ISessionService session, ILogoPickerService imagePicker, IProductImages productImages, ILabelService labels, IInventoryService inventory)
    {
        _inventory = inventory;
        _productImages = productImages;
        _labels = labels;
        Images.CollectionChanged += (_, _) => OnImagesChanged();
        _catalog = catalog;
        _localizer = localizer;
        _session = session;
        _imagePicker = imagePicker;
        Reset();
    }

    /// <summary>Raised after a product was saved; the "Product added" confirmation takes over the pop-up body.</summary>
    public event EventHandler? Saved;

    /// <summary>Raised when the confirmation's Close button is pressed; the pop-up closes.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>True while the confirmation overlay is showing (its summary, the saved check, or the "add another" step).</summary>
    [ObservableProperty]
    public partial bool IsReviewOpen { get; set; }

    /// <summary>Where the confirmation overlay is: reviewing the summary, the saved check, or done.</summary>
    [ObservableProperty]
    public partial ProductConfirmPhase ConfirmPhase { get; set; } = ProductConfirmPhase.Review;

    public bool IsReviewing => ConfirmPhase == ProductConfirmPhase.Review;

    public bool IsSavedCheck => ConfirmPhase == ProductConfirmPhase.Saved;

    public bool IsDone => ConfirmPhase == ProductConfirmPhase.Done;

    /// <summary>True once the product is saved (check shown or final buttons shown).</summary>
    public bool IsSaved => ConfirmPhase != ProductConfirmPhase.Review;

    [ObservableProperty]
    public partial string ReviewTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReviewSubtitle { get; set; } = string.Empty;

    partial void OnConfirmPhaseChanged(ProductConfirmPhase value)
    {
        OnPropertyChanged(nameof(IsReviewing));
        OnPropertyChanged(nameof(IsSavedCheck));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsSaved));
        ReviewTitle = _localizer[value == ProductConfirmPhase.Review ? "Add_ReviewTitle" : "Add_DoneTitle"];
        ReviewSubtitle = _localizer[value == ProductConfirmPhase.Review ? "Add_ReviewSubtitle" : "Add_DoneSubtitle"];
    }

    /// <summary>True when the pop-up edits an existing product (details and prices only); see <see cref="PrepareEdit"/>.</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    public bool IsNotEditing => !IsEditing;

    /// <summary>Edit mode: why a variant could not be removed (it still has stock).</summary>
    [ObservableProperty]
    public partial string VariantNotice { get; set; } = string.Empty;

    public bool HasVariantNotice => VariantNotice.Length > 0;

    partial void OnVariantNoticeChanged(string value) => OnPropertyChanged(nameof(HasVariantNotice));

    /// <summary>Edit mode, step 2: the list of changes is showing and waits for "Confirm and save".</summary>
    [ObservableProperty]
    public partial bool IsConfirmingEdit { get; set; }

    public ObservableCollection<EditChangeViewModel> EditChanges { get; } = [];

    public bool HasEditChanges => EditChanges.Count > 0;

    public bool HasNoEditChanges => EditChanges.Count == 0;

    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotEditing));
        OnPropertyChanged(nameof(HasExistingMatch));
    }

    /// <summary>The articles created by the last save, one per variant.</summary>
    public ObservableCollection<AddedItemViewModel> CompletedItems { get; } = [];

    [ObservableProperty]
    public partial string DoneArticlesText { get; set; } = string.Empty;

    /// <summary>True while labels are being sent to the printer.</summary>
    [ObservableProperty]
    public partial bool IsPrintingLabels { get; set; }

    [ObservableProperty]
    public partial string DoneTotalText { get; set; } = string.Empty;

    public ObservableCollection<string> ProductTypeNames { get; } = [];

    public ObservableCollection<string> CategoryNames { get; } = [];

    public ObservableCollection<string> BrandNames { get; } = [];

    public ObservableCollection<MasterDataSuggestion> FilteredProductTypes { get; } = [];

    public ObservableCollection<MasterDataSuggestion> FilteredCategories { get; } = [];

    public ObservableCollection<MasterDataSuggestion> FilteredBrands { get; } = [];

    public ObservableCollection<ChoiceItemViewModel> Sizes { get; } = [];

    public ObservableCollection<ChoiceItemViewModel> SelectedSizes { get; } = [];

    public ObservableCollection<ChoiceItemViewModel> ProductTypeSizes { get; } = [];

    public ObservableCollection<ChoiceItemViewModel> TypeSizeOptions { get; } = [];

    /// <summary>Every colour, for the multi-select list.</summary>
    public ObservableCollection<ChoiceItemViewModel> Colours { get; } = [];

    /// <summary>The swatches shown in the card: colours the user has selected.</summary>
    public ObservableCollection<ChoiceItemViewModel> VisibleColours { get; } = [];

    public ObservableCollection<ChoiceItemViewModel> QuickPickColours { get; } = [];

    /// <summary>The colours matching the search box in "More colours".</summary>
    public ObservableCollection<ChoiceItemViewModel> FilteredColours { get; } = [];

    public ObservableCollection<ChoiceItemViewModel> FilteredSizes { get; } = [];

    public ObservableCollection<VariantRowViewModel> Variants { get; } = [];

    public ObservableCollection<ProductImageViewModel> Images { get; } = [];

    public string CurrencyCode => _catalog.DefaultCurrencyCode;

    /// <summary>Cost price and margin are hidden from cashiers (docs/product/roles-and-permissions.md).</summary>
    [ObservableProperty]
    public partial bool ShowCost { get; set; }

    [ObservableProperty]
    public partial string ProductType { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Category { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Brand { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ModelLabel { get; set; } = string.Empty;

    /// <summary>Generated from brand, product type and model label until the owner edits it.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SupplierBarcode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CostText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SellingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ColourSearch { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SizeSearch { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProductTypeSizeSearch { get; set; } = string.Empty;

    /// <summary>Name of the existing product with the same brand, product type and model label; empty when none.</summary>
    [ObservableProperty]
    public partial string DuplicateName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DuplicateMessage { get; set; } = string.Empty;

    /// <summary>The product the form points at: one with the same brand, type and model label, or one that has the supplier barcode typed or scanned. Empty when none.</summary>
    [ObservableProperty]
    public partial string ExistingMatchId { get; set; } = string.Empty;

    /// <summary>The "Open existing item" button shows beside the General heading while the form points at an existing product.</summary>
    public bool HasExistingMatch => ExistingMatchId.Length > 0 && !IsEditing;

    partial void OnExistingMatchIdChanged(string value) => OnPropertyChanged(nameof(HasExistingMatch));

    /// <summary>The question "add stock to this item or start from scratch?" is showing, with the item's picture, details and stock.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingOpenExisting { get; set; }

    [ObservableProperty]
    public partial string ExistingName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExistingDetails { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ExistingThumbnail { get; set; }

    [ObservableProperty]
    public partial string ExistingInitial { get; set; } = string.Empty;

    /// <summary>The variants of the item the owner is asked about, with what is on hand.</summary>
    public ObservableCollection<ExistingVariantViewModel> ExistingVariants { get; } = [];

    /// <summary>Adding stock to an existing product: its variants' totals start at what is on hand and can only go up.</summary>
    [ObservableProperty]
    public partial bool IsReceiving { get; set; }

    private bool _receivingPending;

    [ObservableProperty]
    public partial ImageSource? MainImage { get; set; }

    [ObservableProperty]
    public partial string ValidationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GeneralDisclaimer { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PricingDisclaimer { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VariantsDisclaimer { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanSave { get; set; }

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    public partial string SummaryCategory { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryBrand { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummarySelling { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryMargin { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsMarginNegative { get; set; }

    [ObservableProperty]
    public partial bool IsMarginPositive { get; set; }

    [ObservableProperty]
    public partial string SummaryVariants { get; set; } = string.Empty;

    public bool HasDuplicate => DuplicateName.Length > 0;

    /// <summary>Red state of the model label field while brand + type + model already exist (its text shows under the field).</summary>
    public string ModelLabelError => HasDuplicate ? _localizer.Format("Add_DuplicateShort", DuplicateName) : string.Empty;

    public bool ShowValidation => ValidationText.Length > 0 && !HasDuplicate;

    public bool ShowGeneralDisclaimer => GeneralDisclaimer.Length > 0;

    public bool ShowPricingDisclaimer => PricingDisclaimer.Length > 0;

    public bool ShowVariantsDisclaimer => VariantsDisclaimer.Length > 0;

    public bool HasMainImage => MainImage is not null;

    public bool HasNoMainImage => MainImage is null;

    public bool CanAddImage => Images.Count < MaxImages;

    public bool HasImages => Images.Count > 0;

    public string ImagePosition
    {
        get
        {
            var index = Images.ToList().FindIndex(i => ReferenceEquals(i.Preview, MainImage));
            return $"{Math.Max(0, index) + 1} / {Images.Count}";
        }
    }

    public bool HasVariants => Variants.Count > 0;

    public bool HasNoVariants => !HasVariants;

    public bool IsMarginNeutral => !IsMarginNegative && !IsMarginPositive;

    /// <summary>Starts a fresh form with the current master data and the signed-in role's permissions.</summary>
    /// <summary>
    /// Makes the next <see cref="Reset"/> (the pop-up opening) load this product in edit mode instead of an empty form.
    /// Details and prices can be edited and variants added (with opening stock) or removed (only without stock); stock itself changes through stock adjustments.
    /// </summary>
    public void PrepareEdit(InventoryProduct product) => _pendingEdit = product;

    public void Reset()
    {
        _loading = true;
        IsEditing = false;
        IsReceiving = false;
        IsConfirmingOpenExisting = false;
        ExistingMatchId = string.Empty;
        EditChanges.Clear();
        _editOriginal = null;
        _storedImageIds.Clear();
        _storedLinks.Clear();
        _unshownStoredIds.Clear();
        _storedMainImageId = null;
        _storedImagesLoaded = false;
        _editArticleIds.Clear();
        _existingRows.Clear();
        _trashed.Clear();
        _editBaseSizes.Clear();
        _editBaseColours.Clear();
        VariantNotice = string.Empty;
        _touched = false;
        _rows.Clear();
        _removed.Clear();
        _sizesFor = string.Empty;
        IsReviewOpen = false;
        ConfirmPhase = ProductConfirmPhase.Review;
        _pendingProduct = null;
        _pendingRows = [];
        _doneLabels = [];
        CompletedItems.Clear();

        Fill(ProductTypeNames, _catalog.ProductTypes.Where(t => t.IsActive).Select(t => t.Name));
        Fill(CategoryNames, _catalog.Categories);
        Fill(BrandNames, _catalog.Brands);
        FillSuggestions(FilteredProductTypes, ProductTypeNames);
        FillSuggestions(FilteredCategories, CategoryNames);
        FillSuggestions(FilteredBrands, BrandNames);

        ShowCost = RolePermissions.IsAllowed(_session.Role, Permission.SeeCostsAndMargins);
        ProductType = string.Empty;
        Category = string.Empty;
        Brand = string.Empty;
        ModelLabel = string.Empty;
        Name = string.Empty;
        Description = string.Empty;
        SupplierBarcode = string.Empty;
        CostText = string.Empty;
        SellingText = string.Empty;
        ColourSearch = string.Empty;
        SizeSearch = string.Empty;
        ProductTypeSizeSearch = string.Empty;
        Images.Clear();
        MainImage = null;
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(CanAddImage));

        Sizes.Clear();
        Colours.Clear();
        LoadMasterChoices();
        RefreshSizeLists();
        RefreshColourLists();
        RebuildVariants();
        if (_pendingEdit is { } edit)
        {
            _pendingEdit = null;
            ApplyEdit(edit);
        }

        UpdateDuplicate();
        UpdateSummary();
        _loading = false;
        Validate();
    }

    private string FormatPrice(decimal value) => value.ToString("0.00", _localizer.Culture);

    private void ApplyEdit(InventoryProduct edit)
    {
        IsEditing = true;
        IsReceiving = _receivingPending;
        _receivingPending = false;
        _editBrand = edit.Brand;
        _editType = edit.ProductType;
        _editModel = edit.ModelLabel;
        _editOriginal = edit;
        ProductType = edit.ProductType;
        Category = edit.Category;
        Brand = edit.Brand;
        ModelLabel = edit.ModelLabel;
        Name = edit.Name;
        Description = edit.Description;
        SupplierBarcode = edit.SupplierBarcode;

        // The product-level price is the one most variants share; a variant that differs keeps its own price.
        var selling = edit.Variants.GroupBy(v => v.SellingPrice).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        var cost = edit.Variants.GroupBy(v => v.CostPrice).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        _editSelling = selling;
        _editCost = cost;
        SellingText = FormatPrice(selling);
        CostText = ShowCost ? FormatPrice(cost) : string.Empty;

        Variants.Clear();
        var index = 0;
        foreach (var variant in edit.Variants)
        {
            var colour = variant.Colour is null
                ? null
                : _catalog.Colours.FirstOrDefault(c => string.Equals(c.Key, variant.Colour, StringComparison.OrdinalIgnoreCase));
            var row = new VariantRowViewModel(
                variant.Size,
                variant.Colour,
                VariantLabel(variant.Size, variant.Colour),
                colour?.Hex,
                variant.Sku,
                variant.Barcode,
                CurrencyCode,
                ShowCost,
                RemoveVariant)
            {
                IsLocked = true,
                OnHand = variant.OnHand,
                AllowsReceiving = IsReceiving,
            };
            if (IsReceiving)
            {
                // The table shows the total each variant will hold: what is on hand now, to be raised by what arrives.
                row.OpeningStockText = variant.OnHand.ToString(CultureInfo.InvariantCulture);
            }

            row.SetDefaultPrices(CostText, SellingText);
            if (variant.SellingPrice != selling)
            {
                row.MarkPriceCustomized(isCost: false);
                row.SellingPriceText = FormatPrice(variant.SellingPrice);
            }

            if (ShowCost && variant.CostPrice != cost)
            {
                row.MarkPriceCustomized(isCost: true);
                row.CostPriceText = FormatPrice(variant.CostPrice);
            }

            row.IsAlternateRow = index++ % 2 == 1;
            row.PropertyChanged += OnRowChanged;
            _editArticleIds[variant.Sku] = variant.ArticleId;
            _existingRows.Add(row);
            if (!string.IsNullOrEmpty(variant.Size)) _editBaseSizes.Add(ProductNaming.Key(variant.Size));
            if (!string.IsNullOrEmpty(variant.Colour)) _editBaseColours.Add(ProductNaming.Key(variant.Colour));
        }

        TickExistingChoices();
        RebuildVariants();
        _ = LoadStoredImagesAsync(edit.Id);
    }

    /// <summary>Edit mode: shows the product's stored pictures. They load in the background, so the pop-up opens at once; a closed or reset pop-up drops late results.</summary>
    private async Task LoadStoredImagesAsync(string productId)
    {
        var listed = await Task.Run(() => _productImages.List(productId));
        if (_editOriginal?.Id != productId) return;

        // The first picture is the main one: an older product whose main picture was not first shows it first.
        var stored = listed.Where(info => info.IsMain).Concat(listed.Where(info => !info.IsMain)).ToList();
        _storedImageIds.AddRange(stored.Select(info => info.ImageId));
        _storedMainImageId = stored.FirstOrDefault()?.ImageId;
        foreach (var info in stored) _storedLinks[info.ImageId] = info.VariantSku;
        foreach (var info in stored)
        {
            ImageSource? preview;
            try
            {
                preview = await _imagePicker.LoadPreviewAsync(info.MasterFile);
            }
            catch (Exception)
            {
                // Whatever went wrong with one file, the picture stays in the product (kept as not shown) and the others still load.
                preview = null;
            }

            if (_editOriginal?.Id != productId) return;
            if (preview is null)
            {
                _unshownStoredIds.Add(info.ImageId);
                continue;
            }

            var linked = info.VariantSku is { Length: > 0 } sku
                ? Variants.FirstOrDefault(v => string.Equals(v.Sku.Trim(), sku, StringComparison.OrdinalIgnoreCase))
                : null;
            Images.Add(new ProductImageViewModel(info.MasterFile, preview, SelectProductImage, RemoveProductImage, info.ImageId) { LinkedRow = linked });
            MainImage ??= preview;
        }

        // Until this point the list is not the product's pictures, so an early Save must not touch them.
        _storedImagesLoaded = true;

        OnPropertyChanged(nameof(ImagePosition));
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(CanAddImage));
        AddImageCommand.NotifyCanExecuteChanged();
    }

    private List<ImageChoice> ImageChoices() =>
    [
        .. Images.Select((i, index) => new ImageChoice(i.ImageId, i.ImageId is null ? i.Path : null, index == 0, LinkSku(i))),
        .. _unshownStoredIds.Select(id => new ImageChoice(id, null, false, null, KeepVariant: true)),
    ];

    /// <summary>What the edit did to the pictures; null while the stored ones are still loading.</summary>
    private ImageDiff? CurrentImageDiff() => !_storedImagesLoaded ? null : ImageDiff.Compare(
        // A stored picture that cannot be shown keeps its place on disk and is left out of the order comparison.
        [.. _storedImageIds.Where(id => !_unshownStoredIds.Contains(id))],
        _storedMainImageId,
        [.. Images.Select((i, index) => new ImageSlot(i.ImageId, index == 0)), .. _unshownStoredIds.Select(id => new ImageSlot(id, false))]);

    /// <summary>Edit mode: ticks the sizes and colours the product's variants already use, adding any the lists do not offer.</summary>
    private void TickExistingChoices()
    {
        var wasLoading = _loading;
        _loading = true;
        foreach (var row in _existingRows)
        {
            if (!string.IsNullOrEmpty(row.Size)) AddCustomSize(row.Size);
            if (!string.IsNullOrEmpty(row.Colour))
            {
                var colour = Colours.FirstOrDefault(c => ProductNaming.Key(c.Value) == ProductNaming.Key(row.Colour));
                if (colour is not null) colour.IsSelected = true;
                else AddCustomColour(row.Colour);
            }
        }

        RefreshSizeLists();
        RefreshColourLists();
        _loading = wasLoading;
    }

    private static string SlotKey(string? size, string? colour) => $"{ProductNaming.Key(size)}|{ProductNaming.Key(colour)}";

    private static bool IsTicked(IEnumerable<ChoiceItemViewModel> items, string? value) =>
        string.IsNullOrEmpty(value) || items.Any(i => i.IsSelected && ProductNaming.Key(i.Value) == ProductNaming.Key(value));

    private string VariantKeptText(IReadOnlyList<VariantRowViewModel> rows) =>
        string.Format(_localizer.Culture, _localizer["Add_VariantKept"], string.Join(", ", rows.Select(r => r.Label)));

    /// <summary>Edit mode: existing variants with no stock that are no longer in the list. They are switched off on save, never deleted.</summary>
    private List<VariantRowViewModel> RemovedExistingRows() => _existingRows.Where(r => r.OnHand == 0 && !Variants.Contains(r)).ToList();

    /// <summary>Edit mode, step 1: lists what changed and asks for confirmation. Nothing is saved yet.</summary>
    private void ReviewEdit()
    {
        EditChanges.Clear();
        foreach (var change in BuildEditChanges())
        {
            EditChanges.Add(change with { IsAlternateRow = EditChanges.Count % 2 == 1 });
        }

        OnPropertyChanged(nameof(HasEditChanges));
        OnPropertyChanged(nameof(HasNoEditChanges));
        IsConfirmingEdit = true;
    }

    private List<EditChangeViewModel> BuildEditChanges()
    {
        var list = new List<EditChangeViewModel>();
        if (_editOriginal is not { } original)
        {
            return list;
        }

        static string Show(string value) => value.Length == 0 ? "—" : value;

        void Compare(string labelKey, string before, string after)
        {
            before = before.Trim();
            after = after.Trim();
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                list.Add(new EditChangeViewModel(original.Name, _localizer[labelKey], Show(before), Show(after), false));
            }
        }

        Compare("Add_ProductType", _editType, ProductNaming.Clean(ProductType));
        Compare("Add_Category", original.Category, ProductNaming.Clean(Category));
        Compare("Add_Brand", _editBrand, ProductNaming.Clean(Brand));
        Compare("Add_ModelLabel", _editModel, ProductNaming.Clean(ModelLabel));
        Compare("Add_Name", original.Name, ProductNaming.Clean(Name));
        Compare("Add_Description", original.Description, Description);
        Compare("Add_SupplierBarcode", original.SupplierBarcode, SupplierBarcode);

        var sellingDefault = ParsePrice(SellingText, out _) ?? 0m;
        var costDefault = ShowCost ? ParsePrice(CostText, out _) : null;
        if (sellingDefault != _editSelling)
        {
            list.Add(new EditChangeViewModel(original.Name, _localizer["Add_Selling"], Money(_editSelling), Money(sellingDefault), false));
        }

        if (ShowCost && costDefault is { } newCost && newCost != _editCost)
        {
            list.Add(new EditChangeViewModel(original.Name, _localizer["Add_Cost"], Money(_editCost), Money(newCost), false));
        }

        // A variant is listed only when its price changed by itself, not when it simply follows the product price.
        foreach (var row in Variants)
        {
            var before = original.Variants.FirstOrDefault(v => string.Equals(v.Sku, row.Sku, StringComparison.OrdinalIgnoreCase));
            if (before is null)
            {
                continue;
            }

            var sellingNow = ParsePrice(row.SellingPriceText, out _) ?? sellingDefault;
            if (sellingNow != before.SellingPrice && !(before.SellingPrice == _editSelling && sellingNow == sellingDefault))
            {
                list.Add(new EditChangeViewModel(row.Label, _localizer["Add_Selling"], Money(before.SellingPrice), Money(sellingNow), false));
            }

            if (ShowCost)
            {
                var costNow = ParsePrice(row.CostPriceText, out _) ?? costDefault ?? 0m;
                if (costNow != before.CostPrice && !(before.CostPrice == _editCost && costNow == (costDefault ?? 0m)))
                {
                    list.Add(new EditChangeViewModel(row.Label, _localizer["Add_Cost"], Money(before.CostPrice), Money(costNow), false));
                }
            }
        }

        foreach (var row in Variants.Where(v => v.AllowsReceiving))
        {
            if (StockReceiptRules.Received(row.OnHand, row.OpeningStockUnits) is > 0 and var received)
            {
                list.Add(new EditChangeViewModel(row.Label, _localizer["Add_ChangeStockReceived"], row.OnHandText,
                    $"{row.OpeningStockUnits.ToString("N0", _localizer.Culture)} (+{received.ToString("N0", _localizer.Culture)})", false));
            }
        }

        foreach (var row in Variants.Where(v => !v.IsLocked && v.OpeningStockUnits > 0))
        {
            list.Add(new EditChangeViewModel(original.Name, _localizer["Add_ChangeVariantAdded"], "—", $"{row.Label} ({row.OpeningStockUnits.ToString("N0", _localizer.Culture)})", false));
        }

        foreach (var row in RemovedExistingRows())
        {
            list.Add(new EditChangeViewModel(original.Name, _localizer["Add_ChangeVariantRemoved"], row.Label, "—", false));
        }

        var linkChanges = _storedImagesLoaded
            ? Images.Count(i => i.ImageId is not null && _storedLinks.TryGetValue(i.ImageId, out var before) && !string.Equals(before, LinkSku(i), StringComparison.OrdinalIgnoreCase))
            : 0;
        if (linkChanges > 0)
        {
            list.Add(new EditChangeViewModel(original.Name, _localizer["Add_ChangeImageVariants"], "—",
                string.Format(_localizer.Culture, _localizer["Add_ChangeImageVariantsValue"], linkChanges), false));
        }

        if (CurrentImageDiff() is { HasChanges: true } images)
        {
            var parts = new List<string>();
            if (images.RemovedIds.Count > 0) parts.Add(string.Format(_localizer.Culture, _localizer["Add_ChangeImagesRemoved"], images.RemovedIds.Count));
            if (images.AddedCount > 0) parts.Add(string.Format(_localizer.Culture, _localizer["Add_ChangeImagesAdded"], images.AddedCount));
            var after = _storedImageIds.Count - images.RemovedIds.Count + images.AddedCount;
            if (parts.Count > 0)
            {
                list.Add(new EditChangeViewModel(original.Name, _localizer["Add_ChangeImages"], _storedImageIds.Count.ToString(_localizer.Culture),
                    $"{after.ToString(_localizer.Culture)} ({string.Join(", ", parts)})", false));
            }

            if (images.OrderChanged && !images.MainChanged)
            {
                list.Add(new EditChangeViewModel(original.Name, _localizer["Add_ChangeImageOrder"], "—", _localizer["Add_ChangeImageOrderValue"], false));
            }

            if (images.MainChanged)
            {
                list.Add(new EditChangeViewModel(original.Name, _localizer["Add_ChangeMainImage"], images.OldMainPosition.ToString(_localizer.Culture),
                    images.NewMainPosition.ToString(_localizer.Culture), false));
            }
        }

        return list;
    }

    /// <summary>
    /// True while the form holds work that closing the pop-up would lose: in edit mode any change from the stored product,
    /// when adding anything typed or chosen. A saved product (the "added" confirmation) holds nothing.
    /// </summary>
    public bool HasUnsavedChanges
    {
        get
        {
            if (IsEditing)
            {
                return BuildEditChanges().Count > 0;
            }

            if (IsReviewOpen && ConfirmPhase != ProductConfirmPhase.Review)
            {
                return false;
            }

            return Name.Length > 0 || Variants.Count > 0 || Images.Count > 0;
        }
    }

    /// <summary>"Open existing item": asks whether to add stock to the item the form points at or to start from scratch.</summary>
    [RelayCommand]
    private void OpenExisting()
    {
        var product = _inventory.GetProducts().FirstOrDefault(p => p.Id == ExistingMatchId);
        if (product is null)
        {
            UserFeedback.Error("Toast_ExistingNotFound");
            return;
        }

        ExistingName = product.Name;
        ExistingDetails = string.Join(" · ", new[] { product.Brand, product.ProductType, product.Category }.Where(part => part.Length > 0));
        ExistingThumbnail = _productImages.ThumbnailOfProduct(product.Id);
        ExistingInitial = Inventory.ProductInitials.Of(product.Brand, product.ModelLabel, product.Name);
        ExistingVariants.Clear();
        foreach (var variant in product.Variants.OrderBy(v => v.OnHand > 0 ? 0 : 1))
        {
            ExistingVariants.Add(new ExistingVariantViewModel(
                VariantLabel(variant.Size, variant.Colour),
                variant.Barcode.Length > 0 ? variant.Barcode : variant.Sku,
                variant.OnHand.ToString("N0", _localizer.Culture),
                ExistingVariants.Count % 2 == 1,
                variant.OnHand <= 0));
        }

        IsConfirmingOpenExisting = true;
    }

    /// <summary>The two items only look alike: back to the form, nothing changes.</summary>
    [RelayCommand]
    private void StartFresh() => IsConfirmingOpenExisting = false;

    /// <summary>The owner confirmed it is the same item: the form is rebuilt from it, to add stock (and variants) but never to take stock off.</summary>
    [RelayCommand]
    private void UseExisting()
    {
        IsConfirmingOpenExisting = false;
        var product = _inventory.GetProducts().FirstOrDefault(p => p.Id == ExistingMatchId);
        if (product is null)
        {
            return;
        }

        _pendingEdit = product;
        _receivingPending = true;
        Reset();
    }

    /// <summary>Edit mode: the user wants to change stock; the pop-up host closes this form and opens Stock adjustments with these variants.</summary>
    public event EventHandler<IReadOnlyList<string>>? AdjustStockRequested;

    [RelayCommand]
    private void AdjustStock() => AdjustStockRequested?.Invoke(this, [.. _existingRows.Select(row => row.Sku)]);

    /// <summary>Back from the confirmation to the form.</summary>
    [RelayCommand]
    private void CancelConfirm() => IsConfirmingEdit = false;

    /// <summary>The user changed their mind: the changes are thrown away and the pop-up closes without saving.</summary>
    [RelayCommand]
    private void DiscardEdit()
    {
        IsConfirmingEdit = false;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Edit mode, step 2: the user confirmed the listed changes.</summary>
    [RelayCommand]
    private async Task ConfirmEditAsync()
    {
        if (!IsEditing || !HasEditChanges || IsSaving)
        {
            return;
        }

        IsSaving = true;
        try
        {
            await SaveEditAsync();
        }
        finally
        {
            IsSaving = false;
            IsConfirmingEdit = false;
        }
    }

    private async Task SaveEditAsync()
    {
        var sellingDefault = ParsePrice(SellingText, out _) ?? 0m;
        var costDefault = ShowCost ? ParsePrice(CostText, out _) : null;
        var addedVariants = Variants
            .Where(v => !v.IsLocked && v.OpeningStockUnits > 0)
            .Select(v => new NewVariant(v.Size, v.Colour, v.Sku.Trim(), v.InternalBarcode, v.OpeningStockUnits,
                ParsePrice(v.SellingPriceText, out _) ?? sellingDefault,
                ShowCost ? ParsePrice(v.CostPriceText, out _) ?? costDefault : null))
            .ToList();
        var removedIds = RemovedExistingRows().Select(r => _editArticleIds[r.Sku]).ToList();
        var receipts = Variants
            .Where(v => v.AllowsReceiving && StockReceiptRules.Received(v.OnHand, v.OpeningStockUnits) is > 0)
            .Select(v => new StockReceipt(_editArticleIds[v.Sku], StockReceiptRules.Received(v.OnHand, v.OpeningStockUnits) ?? 0))
            .ToList();
        var edit = new ProductEdit(
            _editBrand,
            _editType,
            _editModel,
            ProductNaming.Clean(ProductType),
            ProductNaming.Clean(Category),
            ProductNaming.Clean(Brand),
            ProductNaming.Clean(ModelLabel),
            ProductNaming.Clean(Name),
            Description.Trim(),
            SupplierBarcode.Trim(),
            ShowCost,
            Variants
                .Where(v => _editArticleIds.ContainsKey(v.Sku))
                .Select(v => new EditedVariant(
                    _editArticleIds[v.Sku],
                    ParsePrice(v.SellingPriceText, out _) ?? sellingDefault,
                    ShowCost ? ParsePrice(v.CostPriceText, out _) ?? costDefault : null))
                .ToList(),
            addedVariants,
            removedIds,
            _storedImagesLoaded ? ImageChoices() : null,
            receipts);
        var newLabels = Variants
            .Where(v => !v.IsLocked && v.OpeningStockUnits > 0)
            .Select(v => LabelFor(edit.Name, v.Size, v.Colour, v.Sku.Trim(), v.InternalBarcode, edit.SupplierBarcode, ParsePrice(v.SellingPriceText, out _) ?? sellingDefault, v.OpeningStockUnits))
            .ToList();

        // Stickers for the units that arrived on variants that already existed.
        newLabels.AddRange(Variants
            .Where(v => v.AllowsReceiving && StockReceiptRules.Received(v.OnHand, v.OpeningStockUnits) is > 0)
            .Select(v => LabelFor(edit.Name, v.Size, v.Colour, v.Sku.Trim(), v.InternalBarcode, edit.SupplierBarcode, ParsePrice(v.SellingPriceText, out _) ?? sellingDefault,
                StockReceiptRules.Received(v.OnHand, v.OpeningStockUnits) ?? 0)));
        await UserFeedback.RunAsync("Busy_Saving", () => _catalog.UpdateProductAsync(edit));
        UserFeedback.Success(receipts.Count > 0 ? "Toast_StockAdded" : "Toast_ProductUpdated");
        Saved?.Invoke(this, EventArgs.Empty);
        if (_labels.AutoPrintEnabled && newLabels.Count > 0)
        {
            _ = _labels.PrintAsync(newLabels);
        }

        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    partial void OnProductTypeChanged(string value)
    {
        var info = FindType(value);
        var key = info?.Name ?? string.Empty;
        if (key != _sizesFor)
        {
            _sizesFor = key;
            Sizes.Clear();
            LoadMasterChoices();
            RefreshSizeLists();

            // A different product type has its own size set, so the SKUs built from the old type no longer apply.
            _rows.Clear();
            _removed.Clear();
            if (IsEditing) TickExistingChoices();
            RebuildVariants();
        }

        if (!_loading)
        {
            RegenerateSkus();
        }

        OnFormChanged(updateName: true);
    }

    partial void OnCategoryChanged(string value) => OnFormChanged();

    partial void OnBrandChanged(string value) => OnFormChanged(updateName: true);

    partial void OnModelLabelChanged(string value) => OnFormChanged(updateName: true);

    partial void OnDescriptionChanged(string value) => OnFormChanged();

    partial void OnSupplierBarcodeChanged(string value)
    {
        OnFormChanged();
        if (!_loading)
        {
            UpdateDuplicate();
        }
    }

    partial void OnCostTextChanged(string value)
    {
        OnVariantDefaultsChanged();
        OnFormChanged();
    }

    partial void OnSellingTextChanged(string value)
    {
        OnVariantDefaultsChanged();
        OnFormChanged();
    }

    partial void OnIsMarginNegativeChanged(bool value) => OnPropertyChanged(nameof(IsMarginNeutral));

    partial void OnIsMarginPositiveChanged(bool value) => OnPropertyChanged(nameof(IsMarginNeutral));

    partial void OnColourSearchChanged(string value) => RefreshColourLists();

    partial void OnSizeSearchChanged(string value) => RefreshSizeLists();

    partial void OnProductTypeSizeSearchChanged(string value) => RefreshSizeLists();

    partial void OnDuplicateNameChanged(string value)
    {
        OnPropertyChanged(nameof(HasDuplicate));
        OnPropertyChanged(nameof(ModelLabelError));
        OnPropertyChanged(nameof(ShowValidation));
    }

    partial void OnValidationTextChanged(string value) => OnPropertyChanged(nameof(ShowValidation));

    partial void OnGeneralDisclaimerChanged(string value) => OnPropertyChanged(nameof(ShowGeneralDisclaimer));

    partial void OnPricingDisclaimerChanged(string value) => OnPropertyChanged(nameof(ShowPricingDisclaimer));

    partial void OnVariantsDisclaimerChanged(string value) => OnPropertyChanged(nameof(ShowVariantsDisclaimer));

    partial void OnMainImageChanged(ImageSource? value)
    {
        OnPropertyChanged(nameof(HasMainImage));
        OnPropertyChanged(nameof(HasNoMainImage));
        OnPropertyChanged(nameof(ImagePosition));
        OnPropertyChanged(nameof(CanSetMainImage));
        OnPropertyChanged(nameof(CanLinkVariant));
        OnPropertyChanged(nameof(ShownImageVariant));
        OnPropertyChanged(nameof(HasShownImageVariant));
        OnPropertyChanged(nameof(HasNoShownImageVariant));
        OnPropertyChanged(nameof(HasShownImageVariantSize));
        OnPropertyChanged(nameof(HasShownImageVariantWithoutSize));
        foreach (var image in Images) image.IsSelected = ReferenceEquals(image.Preview, value);
    }

    /// <summary>Adds a size the product type does not list (the "Add size" button) and ticks it.</summary>
    public void AddCustomSize(string? text)
    {
        var size = ProductNaming.Clean(text).ToUpperInvariant();
        if (size.Length == 0)
        {
            return;
        }

        var existing = Sizes.FirstOrDefault(s => ProductNaming.Key(s.Value) == ProductNaming.Key(size));
        if (existing is null)
        {
            existing = new ChoiceItemViewModel(size, size, isQuickPick: false, isCustom: true);
            existing.PropertyChanged += OnChoiceChanged;
            Sizes.Add(existing);
        }

        existing.IsSelected = true;
    }

    /// <summary>Adds a custom colour and selects it for this product.</summary>
    public void AddCustomColour(string? text)
    {
        var colour = ProductNaming.Clean(text);
        if (colour.Length == 0) return;
        var existing = Colours.FirstOrDefault(item => ProductNaming.Key(item.Value) == ProductNaming.Key(colour));
        if (existing is null)
        {
            existing = new ChoiceItemViewModel(colour, colour, Swatch.CustomColourHex, false, isCustom: true);
            existing.PropertyChanged += OnChoiceChanged;
            Colours.Add(existing);
            RefreshColourLists();
        }

        existing.IsSelected = true;
    }

    public void RemoveVariant(VariantRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (IsEditing && row.IsLocked)
        {
            // An existing variant is never removed in the edit form; stock changes go through Stock adjustments.
            VariantNotice = VariantKeptText([row]);
            return;
        }

        _removed.Add(row.Key);
        _rows.Remove(row.Key);
        Variants.Remove(row);
        OnVariantsChanged();
    }

    [RelayCommand(CanExecute = nameof(CanAddImage))]
    private async Task AddImageAsync()
    {
        await AddImagesAsync(await _imagePicker.PickManyAsync());
    }

    public Task AddDroppedImagesAsync(IEnumerable<string> paths) => AddImagesAsync(paths
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Select(path => new PickedLogo(path, System.IO.Path.GetFileName(path), 0)));

    private async Task AddImagesAsync(IEnumerable<PickedLogo> picked)
    {
        var startingCount = Images.Count;
        foreach (var file in picked.Take(MaxImages - Images.Count))
        {
            if (Images.Any(image => string.Equals(image.Path, file.Path, StringComparison.OrdinalIgnoreCase))) continue;
            var preview = await _imagePicker.LoadPreviewAsync(file.Path);
            if (preview is null) continue;
            Images.Add(new ProductImageViewModel(file.Path, preview, SelectProductImage, RemoveProductImage));
            MainImage ??= preview;
        }

        if (Images.Count == startingCount) return;
        OnPropertyChanged(nameof(ImagePosition));
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(CanAddImage));
        AddImageCommand.NotifyCanExecuteChanged();
        Touch();
    }

    [RelayCommand]
    private void SelectImage(ProductImageViewModel? image)
    {
        if (image is not null)
        {
            MainImage = image.Preview;
            OnPropertyChanged(nameof(ImagePosition));
        }
    }

    private void SelectProductImage(ProductImageViewModel image) => SelectImage(image);

    /// <summary>SKU of the variant a picture is linked to, or null when it shows the whole product or the variant is no longer in the list.</summary>
    private string? LinkSku(ProductImageViewModel image) =>
        image.LinkedRow is { } row && Variants.Contains(row) ? row.Sku.Trim() : null;

    /// <summary>The picture shown large.</summary>
    private ProductImageViewModel? ShownImage => Images.FirstOrDefault(i => ReferenceEquals(i.Preview, MainImage));

    /// <summary>The variant picker needs a picture and at least one variant to link it to.</summary>
    public bool CanLinkVariant => HasMainImage && Variants.Count > 0;

    /// <summary>The variant the shown picture is linked to (null: the whole product).</summary>
    public VariantRowViewModel? ShownImageVariant => ShownImage is { } image && LinkSku(image) is not null ? image.LinkedRow : null;

    public bool HasShownImageVariant => ShownImageVariant is not null;

    public bool HasNoShownImageVariant => ShownImageVariant is null;

    public bool HasShownImageVariantSize => ShownImageVariant is { HasSizeBadge: true };

    public bool HasShownImageVariantWithoutSize => ShownImageVariant is { HasSizeBadge: false };

    /// <summary>The variants a picture can be linked to, in table order.</summary>
    public IReadOnlyList<VariantRowViewModel> LinkableVariants => Variants.ToList();

    /// <summary>Links the shown picture to a variant, or to the whole product when <paramref name="row"/> is null.</summary>
    public void LinkShownImage(VariantRowViewModel? row)
    {
        if (ShownImage is not { } image || ReferenceEquals(image.LinkedRow, row)) return;
        image.LinkedRow = row;
        OnPropertyChanged(nameof(ShownImageVariant));
        OnPropertyChanged(nameof(HasShownImageVariant));
        OnPropertyChanged(nameof(HasNoShownImageVariant));
        OnPropertyChanged(nameof(HasShownImageVariantSize));
        OnPropertyChanged(nameof(HasShownImageVariantWithoutSize));
        Touch();
    }

    /// <summary>True when the picture shown large is not the first one, so "Set as main" has something to do.</summary>
    public bool CanSetMainImage => Images.ToList().FindIndex(i => ReferenceEquals(i.Preview, MainImage)) > 0;

    /// <summary>Moves the picture shown large to the first place: the first picture is the main one.</summary>
    [RelayCommand]
    private void SetMainImage()
    {
        var index = Images.ToList().FindIndex(i => ReferenceEquals(i.Preview, MainImage));
        if (index > 0)
        {
            Images.Move(index, 0);
        }
    }

    /// <summary>The list changed (picture added, removed or dragged to a new place): the first one is main, and the counter follows.</summary>
    private void OnImagesChanged()
    {
        for (var index = 0; index < Images.Count; index++)
        {
            Images[index].IsMain = index == 0;
        }

        OnPropertyChanged(nameof(ImagePosition));
        OnPropertyChanged(nameof(CanSetMainImage));
    }

    public void StepImage(int delta)
    {
        if (Images.Count == 0) return;
        var index = Images.ToList().FindIndex(i => ReferenceEquals(i.Preview, MainImage));
        index = (index + delta + Images.Count) % Images.Count;
        MainImage = Images[index].Preview;
        OnPropertyChanged(nameof(ImagePosition));
    }

    public void RemoveProductImage(ProductImageViewModel? image) => RemoveImage(image);

    [RelayCommand]
    private void RemoveImage(ProductImageViewModel? image)
    {
        if (image is null || !Images.Remove(image)) return;
        if (ReferenceEquals(image.Preview, MainImage)) MainImage = Images.FirstOrDefault()?.Preview;
        OnPropertyChanged(nameof(ImagePosition));
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(CanAddImage));
        AddImageCommand.NotifyCanExecuteChanged();
    }

    private NewProduct? _pendingProduct;
    private IReadOnlyList<VariantRowViewModel> _pendingRows = [];

    /// <summary>
    /// The primary action. Saving is a two-step action in both modes: this opens the confirmation (the summary of what will
    /// be added, or the list of changes) and saves nothing; <see cref="ConfirmAddAsync"/> or <see cref="ConfirmEditAsync"/> saves.
    /// </summary>
    [RelayCommand]
    public Task SaveAsync()
    {
        if (!CanSave || IsSaving)
        {
            if (HasDuplicate)
            {
                UserFeedback.Show(Estoq.Core.Feedback.ToastKind.Error, _localizer.Format("Toast_ProductDuplicate", DuplicateName));
            }

            return Task.CompletedTask;
        }

        if (IsEditing)
        {
            ReviewEdit();
        }
        else
        {
            ReviewAdd();
        }

        return Task.CompletedTask;
    }

    /// <summary>Add, step 1: shows the summary of the articles that will be created. Nothing is saved yet; the form is kept.</summary>
    private void ReviewAdd()
    {
        _pendingProduct = BuildNewProduct();
        _pendingRows = Variants.ToList();

        CompletedItems.Clear();
        foreach (var variant in _pendingProduct.Variants.Where(v => v.OpeningStock > 0))
        {
            var row = _pendingRows.FirstOrDefault(r => string.Equals(r.Sku.Trim(), variant.Sku, StringComparison.OrdinalIgnoreCase));
            var label = row is not null && (variant.Size is not null || variant.Colour is not null) ? row.Label : string.Empty;
            var price = variant.SellingPrice ?? _pendingProduct.SellingPrice;
            CompletedItems.Add(new AddedItemViewModel(
                _pendingProduct.Name,
                label,
                variant.Sku,
                Money(price),
                variant.OpeningStock.ToString("N0", _localizer.Culture),
                Money(price * variant.OpeningStock),
                CompletedItems.Count % 2 == 1));
        }

        DoneArticlesText = _pendingProduct.Variants.Sum(v => v.OpeningStock).ToString("N0", _localizer.Culture);
        DoneTotalText = Money(_pendingProduct.Variants.Sum(v => (v.SellingPrice ?? _pendingProduct.SellingPrice) * v.OpeningStock));
        ConfirmPhase = ProductConfirmPhase.Review;
        OnConfirmPhaseChanged(ConfirmPhase);
        IsReviewOpen = true;
    }

    /// <summary>Back from the confirmation to the form; everything typed is kept.</summary>
    [RelayCommand]
    private void CancelReview()
    {
        if (ConfirmPhase == ProductConfirmPhase.Review)
        {
            IsReviewOpen = false;
        }
    }

    /// <summary>
    /// Esc: steps back from the add confirmation to the form (true), or does nothing and lets the pop-up close (false),
    /// for example once the product is saved.
    /// </summary>
    public bool TryStepBack()
    {
        if (IsReviewOpen && ConfirmPhase == ProductConfirmPhase.Review)
        {
            IsReviewOpen = false;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Add, step 2: saves the product and its variants in one step, shows a check, then switches the buttons to
    /// "Add another product" and Close.
    /// </summary>
    [RelayCommand]
    private async Task ConfirmAddAsync()
    {
        if (!IsReviewOpen || ConfirmPhase != ProductConfirmPhase.Review || IsSaving || _pendingProduct is not { } product)
        {
            return;
        }

        IsSaving = true;
        try
        {
            var added = await UserFeedback.RunAsync("Busy_Saving", () => _catalog.SaveAsync(product));
            ShowCompleted(added, _pendingRows);
            ConfirmPhase = ProductConfirmPhase.Saved;
            OnConfirmPhaseChanged(ConfirmPhase);
            UserFeedback.Success("Toast_ProductAdded", added.Count > 0 ? new NotificationTarget(NotificationTargetKind.Article, added[0].ArticleId) : null, added.Count > 0 ? added[0].Name : string.Empty);
            Saved?.Invoke(this, EventArgs.Empty);
            if (_labels.AutoPrintEnabled && _doneLabels.Count > 0)
            {
                _ = PrintDoneLabelsAsync();
            }
        }
        finally
        {
            IsSaving = false;
        }

        // Hold the check so the user sees the save succeeded, then morph into the next actions.
        await Task.Delay(700);
        if (ConfirmPhase != ProductConfirmPhase.Saved)
        {
            return;
        }

        ConfirmPhase = ProductConfirmPhase.Done;
        OnConfirmPhaseChanged(ConfirmPhase);
    }

    private NewProduct BuildNewProduct()
    {
        var cost = ShowCost ? ParsePrice(CostText, out _) : null;
        return new NewProduct(
            ProductNaming.Clean(ProductType),
            ProductNaming.Clean(Category),
            ProductNaming.Clean(Brand),
            ProductNaming.Clean(ModelLabel),
            ProductNaming.Clean(Name),
            Description.Trim(),
            SupplierBarcode.Trim(),
            cost,
            ParsePrice(SellingText, out _) ?? 0m,
            Images.Select(i => i.Path).ToList(),
            Variants
                .Select(v => new NewVariant(v.Size, v.Colour, v.Sku.Trim(), v.InternalBarcode, v.OpeningStockUnits,
                    !v.IsSellingPriceCustomized || string.IsNullOrWhiteSpace(v.SellingPriceText) ? null : decimal.Parse(v.SellingPriceText.Trim(), NumberStyles.Number, _localizer.Culture),
                    !v.IsCostPriceCustomized || string.IsNullOrWhiteSpace(v.CostPriceText) ? null : decimal.Parse(v.CostPriceText.Trim(), NumberStyles.Number, _localizer.Culture)))
                .ToList(),
            0,
            [.. Images.Select(LinkSku)]);
    }

    private void ShowCompleted(IReadOnlyList<AddedArticle> added, IReadOnlyList<VariantRowViewModel> rows)
    {
        CompletedItems.Clear();
        foreach (var article in added)
        {
            var row = rows.FirstOrDefault(r => string.Equals(r.Sku.Trim(), article.Sku, StringComparison.OrdinalIgnoreCase));
            var label = row is not null && (article.Size is not null || article.Colour is not null) ? row.Label : string.Empty;
            CompletedItems.Add(new AddedItemViewModel(
                article.Name,
                label,
                article.Sku,
                Money(article.SellingPrice),
                article.OpeningStock.ToString("N0", _localizer.Culture),
                Money(article.SellingPrice * article.OpeningStock),
                CompletedItems.Count % 2 == 1));
        }

        _doneLabels = [.. added.Select(article =>
        {
            var row = rows.FirstOrDefault(r => string.Equals(r.Sku.Trim(), article.Sku, StringComparison.OrdinalIgnoreCase));
            return LabelFor(article.Name, article.Size, article.Colour, article.Sku, article.Barcode, _pendingProduct?.SupplierBarcode ?? string.Empty, article.SellingPrice, article.OpeningStock);
        })];

        // Articles added is the units received in this movement; total price is selling price times units.
        DoneArticlesText = added.Sum(item => item.OpeningStock).ToString("N0", _localizer.Culture);
        DoneTotalText = Money(added.Sum(item => item.SellingPrice * item.OpeningStock));
    }

    /// <summary>Print labels on the confirmation: one sticker per unit added. Also the way to reprint after the automatic print.</summary>
    [RelayCommand]
    private Task PrintLabelsAsync() => PrintDoneLabelsAsync();

    private async Task PrintDoneLabelsAsync()
    {
        if (IsPrintingLabels || _doneLabels.Count == 0)
        {
            return;
        }

        IsPrintingLabels = true;
        try
        {
            await _labels.PrintAsync(_doneLabels);
        }
        finally
        {
            IsPrintingLabels = false;
        }
    }

    private LabelJob LabelFor(string name, string? size, string? colour, string sku, string barcode, string supplierBarcode, decimal price, int units) =>
        _labels.Job(new LabelSource(name, size, colour, sku, barcode, supplierBarcode, CurrencyFormat.Amount(price, _catalog.DefaultCurrencyCode, _localizer.Culture)), units);

    /// <summary>Leaves the confirmation, clears the form and keeps the pop-up open for the next product.</summary>
    [RelayCommand]
    private void AddAnother() => Reset();

    /// <summary>Closes the confirmation and the pop-up.</summary>
    [RelayCommand]
    private void Done() => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void OnChoiceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName != nameof(ChoiceItemViewModel.IsSelected) || sender is not ChoiceItemViewModel item)
        {
            return;
        }

        if (IsEditing)
        {
            var isColour = item.Hex is not null;
            var affected = _existingRows
                .Where(r => ProductNaming.Key(isColour ? r.Colour : r.Size) == ProductNaming.Key(item.Value) && !_trashed.Contains(r.Sku))
                .ToList();
            var inUse = item.IsSelected ? new List<VariantRowViewModel>() : affected;
            if (inUse.Count > 0)
            {
                // Unticking would drop variants that already exist: put the tick back and say why.
                _loading = true;
                item.IsSelected = true;
                _loading = false;
                VariantNotice = VariantKeptText(inUse);
                return;
            }

            VariantNotice = string.Empty;
            if (item.IsSelected)
            {
                foreach (var row in affected) _trashed.Remove(row.Sku);
            }
        }

        if (item.IsSelected)
        {
            // Ticking a size or colour again brings back variants the owner had deleted for it.
            _removed.RemoveWhere(key => key.Split('|').Contains(item.Value));
        }

        if (item.Hex is not null)
        {
            RefreshColourLists();
        }
        else
        {
            RefreshSizeLists();
        }

        RebuildVariants();
        OnFormChanged();
    }

    private void OnFormChanged(bool updateName = false)
    {
        if (_loading)
        {
            return;
        }

        Touch();
        if (updateName)
        {
            SetName(GeneratedName());

            UpdateDuplicate();
        }

        UpdateSummary();
        Validate();
    }

    private void Touch() => _touched = true;

    private string GeneratedName() => ProductNaming.GenerateName(Brand, ProductType, ModelLabel);

    private void SetName(string name)
    {
        Name = name;
    }

    private ProductTypeInfo? FindType(string? name)
    {
        var key = ProductNaming.Key(name);
        return key.Length == 0 ? null : _catalog.ProductTypes.FirstOrDefault(t => ProductNaming.Key(t.Name) == key);
    }

    private void UpdateDuplicate()
    {
        // The product being edited is of course "found"; only a clash with a different product counts.
        if (IsEditing && new ProductIdentity(Brand, ProductType, ModelLabel) == new ProductIdentity(_editBrand, _editType, _editModel))
        {
            DuplicateMessage = string.Empty;
            DuplicateName = string.Empty;
            ExistingMatchId = string.Empty;
            return;
        }

        var found = ProductDuplicateCheck.Find(_catalog.ExistingProducts, new ProductIdentity(Brand, ProductType, ModelLabel));
        DuplicateMessage = found is null ? string.Empty : _localizer.Format("Add_Duplicate", found.Name);
        DuplicateName = found?.Name ?? string.Empty;

        // A barcode already booked points at the same item. It never blocks saving: two different items can arrive with one barcode.
        var byBarcode = IsEditing ? null : _catalog.FindProductByBarcode(SupplierBarcode);
        ExistingMatchId = (found ?? byBarcode)?.Id ?? string.Empty;
    }

    private void RefreshColourLists()
    {
        VisibleColours.Clear();
        foreach (var colour in Colours.Where(c => c.IsSelected))
        {
            VisibleColours.Add(colour);
        }

        QuickPickColours.Clear();
        var commonColours = new HashSet<string>(
            ["WHITE", "BLACK", "NAVY", "EMERALD GREEN", "CHERRY RED", "BEIGE", "BLUSH PINK", "CHOCOLATE BROWN"],
            StringComparer.Ordinal);
        foreach (var colour in Colours.Where(c => commonColours.Contains(ProductNaming.Key(c.Value)) || c.IsSelected)
                     .OrderByDescending(colour => colour.IsSelected))
        {
            QuickPickColours.Add(colour);
        }

        var search = ProductNaming.Key(ColourSearch);
        FilteredColours.Clear();
        foreach (var colour in Colours.Where(c => search.Length == 0 || ProductNaming.Key(c.Label).Contains(search, StringComparison.Ordinal))
                     .OrderByDescending(colour => colour.IsSelected))
        {
            FilteredColours.Add(colour);
        }
    }

    private void RefreshSizeLists()
    {
        var search = ProductNaming.Key(SizeSearch);
        FilteredSizes.Clear();
        foreach (var size in Sizes.Where(item => search.Length == 0 || ProductNaming.Key(item.Label).Contains(search, StringComparison.Ordinal)))
        {
            FilteredSizes.Add(size);
        }

        SelectedSizes.Clear();
        foreach (var size in Sizes.Where(item => item.IsSelected)) SelectedSizes.Add(size);

        var typeSearch = ProductNaming.Key(ProductTypeSizeSearch);
        var typeSizes = FindType(ProductType)?.Sizes ?? (string.IsNullOrWhiteSpace(ProductType) ? new[] { "XS", "S", "M", "L", "XL" } : Array.Empty<string>());
        TypeSizeOptions.Clear();
        var availableTypeSizes = Sizes.Where(item => item.IsCustom || typeSizes.Any(value => ProductNaming.Key(value) == ProductNaming.Key(item.Value))).ToList();
        foreach (var size in availableTypeSizes.Where(item =>
                    (typeSearch.Length == 0 || ProductNaming.Key(item.Label).Contains(typeSearch, StringComparison.Ordinal)))
                     .OrderByDescending(item => item.IsSelected))
        {
            TypeSizeOptions.Add(size);
        }

        ProductTypeSizes.Clear();
        var displaySizes = availableTypeSizes.Where(item => item.IsSelected)
            .Concat(availableTypeSizes.Where(item => !item.IsSelected).Take(Math.Max(0, 5 - availableTypeSizes.Count(item => item.IsSelected))))
            .ToList();
        foreach (var size in displaySizes)
        {
            ProductTypeSizes.Add(size);
        }
    }

    private void LoadMasterChoices()
    {
        var typeInfo = FindType(ProductType);
        var typeSizes = typeInfo?.Sizes ?? (string.IsNullOrWhiteSpace(ProductType) ? new[] { "XS", "S", "M", "L", "XL" } : Array.Empty<string>());
        var typeSizeKeys = typeSizes.Select(ProductNaming.Key).ToHashSet(StringComparer.Ordinal);
        Sizes.Clear();
        foreach (var size in _catalog.Sizes.Where(item => item.IsActive && (typeInfo is null
                    ? string.IsNullOrWhiteSpace(ProductType) && item.ProductTypeId.Length == 0
                    : item.ProductTypeId == typeInfo.Id))
                .OrderBy(item => item.SortOrder))
        {
            var isProductTypeSize = typeSizeKeys.Contains(ProductNaming.Key(size.Name));
            var item = new ChoiceItemViewModel(size.Name, size.Name, isQuickPick: false,
                sortOrder: isProductTypeSize ? int.MaxValue : size.SortOrder);
            item.PropertyChanged += OnChoiceChanged;
            Sizes.Add(item);
        }

        foreach (var typeSize in typeSizes.Where(size => !Sizes.Any(item => ProductNaming.Key(item.Value) == ProductNaming.Key(size))))
        {
            var item = new ChoiceItemViewModel(typeSize, typeSize, sortOrder: int.MaxValue, isCustom: true);
            item.PropertyChanged += OnChoiceChanged;
            Sizes.Add(item);
        }

        Colours.Clear();
        foreach (var colour in _catalog.Colours.Where(item => item.IsActive))
        {
            var colourKey = ProductNaming.Key(colour.Key);
            var isDefault = colourKey is "WHITE" or "BLACK" or "NAVY" or "EMERALD GREEN" or "CHERRY RED"
                or "BEIGE" or "BLUSH PINK" or "CHOCOLATE BROWN";
            var item = new ChoiceItemViewModel(colour.Key, colour.Key, colour.Hex, isQuickPick: isDefault);
            item.PropertyChanged += OnChoiceChanged;
            Colours.Add(item);
        }

        RefreshColourLists();
    }

    private void RebuildVariants()
    {
        if (IsEditing)
        {
            RebuildEditVariants();
            return;
        }

        var sizes = Sizes.Where(s => s.IsSelected).ToList();
        var colours = Colours.Where(c => c.IsSelected).ToList();
        IReadOnlyList<VariantSlot> slots = sizes.Count == 0 && colours.Count == 0
            ? Array.Empty<VariantSlot>()
            : VariantPlanner.Plan(sizes.Select(s => s.Value), colours.Select(c => c.Value));

        var rows = new List<VariantRowViewModel>(slots.Count);
        var taken = new HashSet<string>(_catalog.TakenSkus, StringComparer.OrdinalIgnoreCase);
        foreach (var slot in slots)
        {
            var key = $"{slot.Size}|{slot.Colour}";
            if (_removed.Contains(key))
            {
                continue;
            }

            if (!_rows.TryGetValue(key, out var row))
            {
                var colour = colours.FirstOrDefault(c => c.Value == slot.Colour);
                row = new VariantRowViewModel(
                    slot.Size,
                    slot.Colour,
                    VariantLabel(slot.Size, colour?.Value),
                    colour?.Hex,
                    SkuGenerator.Generate(ProductType, slot.Colour, slot.Size, taken),
                    string.Empty,
                    CurrencyCode,
                    ShowCost,
                    RemoveVariant);
                row.SetDefaultPrices(CostText, SellingText);
                row.PropertyChanged += OnRowChanged;
                _rows[key] = row;
            }

            taken.Add(row.Sku);
            rows.Add(row);
        }

        // A row keeps its place in the cache only while its size and colour are still ticked.
        foreach (var stale in _rows.Where(r => !rows.Contains(r.Value) && !_removed.Contains(r.Key)).Select(r => r.Key).ToList())
        {
            _rows.Remove(stale);
        }

        Variants.Clear();
        foreach (var row in rows)
        {
            row.IsAlternateRow = rows.IndexOf(row) % 2 == 1;
            Variants.Add(row);
        }

        OnVariantsChanged();
    }

    /// <summary>
    /// Edit mode: the existing variants (never regenerated) followed by new rows for newly ticked sizes and colours.
    /// A combination the product already had is not offered again, and a size or colour it already had adds nothing new.
    /// </summary>
    private void RebuildEditVariants()
    {
        var sizes = Sizes.Where(s => s.IsSelected).ToList();
        var colours = Colours.Where(c => c.IsSelected).ToList();
        // Existing variants with stock first, those with none last (stable, so each group keeps its size order).
        var rows = _existingRows
            .Where(r => !_trashed.Contains(r.Sku) && IsTicked(Sizes, r.Size) && IsTicked(Colours, r.Colour))
            .OrderBy(r => r.OnHand > 0 ? 0 : 1)
            .ToList();
        var existingKeys = _existingRows.Select(r => SlotKey(r.Size, r.Colour)).ToHashSet(StringComparer.Ordinal);
        var newRows = new List<VariantRowViewModel>();
        if (sizes.Count > 0 || colours.Count > 0)
        {
            var taken = new HashSet<string>(_catalog.TakenSkus, StringComparer.OrdinalIgnoreCase);
            foreach (var slot in VariantPlanner.Plan(sizes.Select(s => s.Value), colours.Select(c => c.Value)))
            {
                var key = $"{slot.Size}|{slot.Colour}";
                var isNewChoice = (!string.IsNullOrEmpty(slot.Size) && !_editBaseSizes.Contains(ProductNaming.Key(slot.Size)))
                    || (!string.IsNullOrEmpty(slot.Colour) && !_editBaseColours.Contains(ProductNaming.Key(slot.Colour)));
                if (!isNewChoice || existingKeys.Contains(SlotKey(slot.Size, slot.Colour)) || _removed.Contains(key))
                {
                    continue;
                }

                if (!_rows.TryGetValue(key, out var row))
                {
                    var colour = colours.FirstOrDefault(c => c.Value == slot.Colour);
                    row = new VariantRowViewModel(
                        slot.Size,
                        slot.Colour,
                        VariantLabel(slot.Size, colour?.Value),
                        colour?.Hex,
                        SkuGenerator.Generate(ProductType, slot.Colour, slot.Size, taken),
                        string.Empty,
                        CurrencyCode,
                        ShowCost,
                        RemoveVariant);
                    row.SetDefaultPrices(CostText, SellingText);
                    row.PropertyChanged += OnRowChanged;
                    _rows[key] = row;
                }

                taken.Add(row.Sku);
                newRows.Add(row);
            }
        }

        foreach (var stale in _rows.Where(r => !newRows.Contains(r.Value) && !_removed.Contains(r.Key)).Select(r => r.Key).ToList())
        {
            _rows.Remove(stale);
        }

        rows.AddRange(newRows);
        Variants.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].IsAlternateRow = i % 2 == 1;
            Variants.Add(rows[i]);
        }

        OnVariantsChanged();
    }

    private string VariantLabel(string? size, string? colourLabel) => (size, colourLabel) switch
    {
        (null, null) => _localizer["Add_PlainVariant"],
        (null, _) => colourLabel!,
        (_, null) => size,
        _ => $"{colourLabel} – {size}",
    };

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        if (sender is VariantRowViewModel row && e.PropertyName == nameof(VariantRowViewModel.CostPriceText))
        {
            if (!row.IsUpdatingDefaultPrices) row.MarkPriceCustomized(isCost: true);
            Touch();
            Validate();
        }
        else if (sender is VariantRowViewModel sellingRow && e.PropertyName == nameof(VariantRowViewModel.SellingPriceText))
        {
            if (!sellingRow.IsUpdatingDefaultPrices) sellingRow.MarkPriceCustomized(isCost: false);
            Touch();
            Validate();
        }
        else if (e.PropertyName == nameof(VariantRowViewModel.OpeningStockText))
        {
            Touch();
            Validate();
        }
    }

    /// <summary>The SKU starts with the product type, so a changed type rebuilds every SKU the owner did not type over.</summary>
    private void RegenerateSkus()
    {
        // Generated SKUs are immutable on the form. Rebuilding the variants regenerates them
        // when the product type changes.
    }

    private void OnVariantsChanged()
    {
        OnPropertyChanged(nameof(HasVariants));
        OnPropertyChanged(nameof(HasNoVariants));
        OnPropertyChanged(nameof(CanLinkVariant));
        OnPropertyChanged(nameof(ShownImageVariant));
        OnPropertyChanged(nameof(HasShownImageVariant));
        OnPropertyChanged(nameof(HasNoShownImageVariant));
        OnPropertyChanged(nameof(HasShownImageVariantSize));
        OnPropertyChanged(nameof(HasShownImageVariantWithoutSize));
        UpdateSummary();
        Validate();
    }

    private void OnVariantDefaultsChanged()
    {
        foreach (var row in Variants)
        {
            row.SetDefaultPrices(CostText, SellingText);
        }
    }

    private void UpdateSummary()
    {
        SummaryCategory = ProductNaming.Clean(Category);
        SummaryBrand = ProductNaming.Clean(Brand);

        var selling = ParsePrice(SellingText, out var sellingBad);
        SummarySelling = selling is { } s && !sellingBad ? Money(s) : Dash;

        var cost = ParsePrice(CostText, out var costBad);
        if (ShowCost && cost is { } c && selling is { } price && !costBad && !sellingBad)
        {
            var margin = ProductPricing.Estimate(c, price);
            SummaryMargin = margin.Percent is { } p
                ? $"{margin.Amount.ToString("N0", _localizer.Culture)} ({p.ToString("N0", _localizer.Culture)}%)"
                : Dash;
            IsMarginNegative = margin.Amount < 0;
            IsMarginPositive = margin.Amount > 0;
        }
        else
        {
            SummaryMargin = Dash;
            IsMarginNegative = false;
            IsMarginPositive = false;
        }

        var sizeCount = Sizes.Count(x => x.IsSelected);
        var colourCount = Colours.Count(x => x.IsSelected);
        var total = Variants.Count;
        SummaryVariants = (sizeCount, colourCount) switch
        {
            (0, 0) => total.ToString(CultureInfo.CurrentCulture),
            (_, 0) => $"{total} ({Plural(sizeCount, "Add_SizeOne", "Add_SizeMany")})",
            (0, _) => $"{total} ({Plural(colourCount, "Add_ColourOne", "Add_ColourMany")})",
            _ => $"{total} ({Plural(sizeCount, "Add_SizeOne", "Add_SizeMany")} × {Plural(colourCount, "Add_ColourOne", "Add_ColourMany")})",
        };
    }

    private const string Dash = "—";

    private string Plural(int count, string oneKey, string manyKey) => $"{count} {_localizer[count == 1 ? oneKey : manyKey]}";

    private string Money(decimal amount) => $"{amount.ToString("N2", _localizer.Culture)} {_catalog.DefaultCurrencyCode}";

    private decimal? ParsePrice(string text, out bool invalid)
    {
        invalid = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (decimal.TryParse(text.Trim(), NumberStyles.Number, _localizer.Culture, out var value))
        {
            return value;
        }

        invalid = true;
        return null;
    }

    private bool IsValidPrice(string text) => decimal.TryParse(text.Trim(), NumberStyles.Number, _localizer.Culture, out var value) && value >= 0;

    private void Validate()
    {
        var selling = ParsePrice(SellingText, out var sellingBad);
        var costBad = false;
        decimal? cost = null;
        if (ShowCost)
        {
            cost = ParsePrice(CostText, out costBad);
        }

        var draft = new ProductDraft(
            ProductType,
            Category,
            Brand,
            ModelLabel,
            Name,
            cost,
            selling,
            Variants.Select(v => new VariantDraft(v.Sku, v.OpeningStockUnits)).ToList());

        var code = sellingBad || costBad ? ProductValidationCode.PriceInvalid : ProductRules.Validate(draft);
        var variantPriceBad = Variants.Any(v =>
            (v.CostPriceText.Length > 0 && !IsValidPrice(v.CostPriceText))
            || (v.SellingPriceText.Length > 0 && !IsValidPrice(v.SellingPriceText)));
        string message;
        var section = "";
        if (code != ProductValidationCode.None)
        {
            message = _localizer[$"Error_{code}"];
            section = code switch
            {
                ProductValidationCode.ProductTypeRequired or ProductValidationCode.CategoryRequired or
                    ProductValidationCode.BrandRequired or ProductValidationCode.ModelLabelRequired or
                    ProductValidationCode.NameRequired => "general",
                ProductValidationCode.SellingPriceRequired or ProductValidationCode.PriceInvalid => "pricing",
                ProductValidationCode.SkuRequired or ProductValidationCode.SkuDuplicate or
                    ProductValidationCode.StockInvalid => "variants",
                _ => "",
            };
        }
        else if (IsReceiving && Variants.Any(row => row.HasStockError))
        {
            message = _localizer["Error_StockBelowOnHand"];
            section = "variants";
        }
        else if (HasDuplicate)
        {
            message = _localizer.Format("Add_DuplicateShort", DuplicateName);
        }
        else if (Variants.Count == 0)
        {
            message = _localizer["Error_NoVariants"];
            section = "variants";
        }
        else if (!IsEditing && Variants.All(v => v.OpeningStockUnits == 0))
        {
            message = _localizer["Error_NoStock"];
            section = "variants";
        }
        else if (variantPriceBad)
        {
            message = _localizer["Error_PriceInvalid"];
            section = "variants";
        }
        else if (!IsEditing && Variants.Any(v => _catalog.TakenSkus.Contains(v.Sku.Trim())))
        {
            message = _localizer[$"Error_{ProductValidationCode.SkuDuplicate}"];
            section = "variants";
        }
        else
        {
            message = string.Empty;
        }

        CanSave = message.Length == 0 && !IsSaving;

        // Keep feedback beside its section heading so field errors never change the form's height.
        GeneralDisclaimer = _touched && section == "general" ? $"— {message}" : string.Empty;
        PricingDisclaimer = _touched && section == "pricing" ? $"— {message}" : string.Empty;
        VariantsDisclaimer = _touched && section == "variants" ? $"— {message}" : string.Empty;
        ValidationText = _touched ? message : string.Empty;
        SaveCommand.NotifyCanExecuteChanged();
    }

    private static void Fill(ObservableCollection<string> target, IEnumerable<string> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }

    private static void FillSuggestions(ObservableCollection<MasterDataSuggestion> target, IEnumerable<string> values)
    {
        target.Clear();
        foreach (var value in values) target.Add(new MasterDataSuggestion(value, false));
    }
}

/// <summary>One variant of the item the owner is asked about: its label, the code to recognise it by and what is on hand.</summary>
public sealed record ExistingVariantViewModel(string Label, string Code, string OnHand, bool IsAlternateRow, bool IsOutOfStock)
{
    public double RowOpacity => IsOutOfStock ? 0.5 : 1;
}

/// <summary>A selectable master-data value, or an inline create action for an unmatched value.</summary>
public sealed record MasterDataSuggestion(string Value, bool IsCreate)
{
    public string DisplayText => IsCreate ? $"+ {Value}" : Value;
}

/// <summary>Stages of the Add product confirmation buttons.</summary>
public enum ProductConfirmPhase
{
    /// <summary>Summary shown; Confirm and Cancel.</summary>
    Review,

    /// <summary>Product saved; the Confirm button shows a check.</summary>
    Saved,

    /// <summary>"Add another product" and Close.</summary>
    Done,
}
