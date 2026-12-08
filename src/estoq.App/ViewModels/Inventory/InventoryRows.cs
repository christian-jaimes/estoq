using CommunityToolkit.Mvvm.ComponentModel;
using Estoq.App.Services;

namespace Estoq.App.ViewModels.Inventory;

/// <summary>The stock filter picked by clicking a KPI card above the product table.</summary>
public enum InventoryTab
{
    All,
    In,
    Low,
    Out,
}

public enum InventorySort
{
    Name,
    Quantity,
    Price,
    Updated,
}

/// <summary>The tabs of the detail panel.</summary>
public enum InventoryDetailTab
{
    Overview,
    Variants,
    History,
}

/// <summary>The look of a status badge: "success", "warning", "danger" or "neutral". The words always come with it.</summary>
public static class StatusKinds
{
    public const string Success = "success";
    public const string Warning = "warning";
    public const string Danger = "danger";
    public const string Neutral = "neutral";
}


/// <summary>The letters on a product's placeholder tile (shown only when it has no picture).</summary>
public static class ProductInitials
{
    /// <summary>
    /// The first letter of the brand and of the model label ("Atlas Label" + "Essential 002" gives "AE"). With only one of them the tile shows that
    /// letter; with neither it falls back to the first letter of the name.
    /// </summary>
    public static string Of(string? brand, string? modelLabel, string name)
    {
        var letters = $"{First(brand)}{First(modelLabel)}";
        return letters.Length > 0 ? letters : First(name);
    }

    private static string First(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length > 0 ? trimmed[..1].ToUpperInvariant() : string.Empty;
    }
}

/// <summary>One row of the product table.</summary>
public sealed partial class InventoryRowViewModel : ObservableObject
{
    /// <summary>The colour of the product when all its variants share one; empty when they differ (no dot is drawn).</summary>
    public string? Hex { get; }

    public bool HasColour => Hex is { Length: 7 };

    public InventoryRowViewModel(
        string id,
        string name,
        string code,
        string category,
        string brand,
        string variantsText,
        string stockText,
        string priceText,
        string statusKind,
        string statusText,
        bool isAlternateRow,
        bool isSelected,
        string? thumbnailFile = null,
        string modelLabel = "",
        string? hex = null)
    {
        ThumbnailFile = thumbnailFile;
        Hex = hex;
        Id = id;
        Name = name;
        Code = code;
        Initial = ProductInitials.Of(brand, modelLabel, name);
        Category = category;
        Brand = brand;
        VariantsText = variantsText;
        StockText = stockText;
        PriceText = priceText;
        StatusKind = statusKind;
        StatusText = statusText;
        IsAlternateRow = isAlternateRow;
        IsSelected = isSelected;
    }

    public string Id { get; }

    public string Name { get; }

    public string Code { get; }

    /// <summary>Brand and model label initials, shown on the tile when the product has no picture.</summary>
    public string Initial { get; }

    /// <summary>Full path of the main thumbnail, or null.</summary>
    public string? ThumbnailFile { get; }

    public string Category { get; }

    public string Brand { get; }

    public string VariantsText { get; }

    public string StockText { get; }

    /// <summary>Selling price, or the lowest to highest price when the variants differ.</summary>
    public string PriceText { get; }

    public string StatusKind { get; }

    public string StatusText { get; }

    public bool IsAlternateRow { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A label and its value in the Overview tab.</summary>
public sealed record DetailLine(string Label, string Value, bool ShowDivider);

/// <summary>One variant in the Variants tab: the colour circle with the size written in it, then the variant name, SKU, stock and price.</summary>
public sealed record VariantRowViewModel(
    string Hex,
    string SizeText,
    bool UseDarkText,
    string Title,
    string Sku,
    string Barcode,
    bool HasBarcode,
    string QuantityText,
    string PriceText,
    bool IsAlternateRow,
    int OnHand = 0,
    string Size = "",
    string Colour = "",
    string? ThumbnailFile = null,
    string Initial = "")
{
    /// <summary>The colour dot at the picture's bottom right (the variant's colour).</summary>
    public bool HasColour => Hex is { Length: 7 };

    /// <summary>A variant with nothing on hand is listed last and dimmed.</summary>
    public bool IsOutOfStock => OnHand <= 0;

    public double RowOpacity => IsOutOfStock ? 0.5 : 1;
}

/// <summary>One stock movement in the History tab.</summary>
public sealed record MovementRowViewModel(string TypeText, string QuantityText, string Location, string WhenText, bool IsAlternateRow, string MovementId = "");

/// <summary>Everything the detail panel shows for the selected product, built once per selection.</summary>
public sealed class ProductDetailViewModel
{
    public ProductDetailViewModel(
        string name,
        string code,
        IReadOnlyList<DetailLine> overview,
        IReadOnlyList<VariantRowViewModel> variants,
        IReadOnlyList<MovementRowViewModel> history,
        string? pictureFile = null,
        string supplierBarcode = "",
        string brand = "",
        string modelLabel = "")
    {
        PictureFile = pictureFile;
        SupplierBarcode = supplierBarcode;
        Name = name;
        Code = code;
        Initial = ProductInitials.Of(brand, modelLabel, name);
        Overview = overview;
        Variants = variants;
        History = history;
        HasHistory = history.Count > 0;
    }

    public string Name { get; }

    public string Code { get; }

    public string Initial { get; }

    /// <summary>The supplier's barcode, which a label can carry when the store chooses so (Settings > Store).</summary>
    public string SupplierBarcode { get; }

    /// <summary>Full path of the main full-size picture, or null.</summary>
    public string? PictureFile { get; }

    public IReadOnlyList<DetailLine> Overview { get; }

    public IReadOnlyList<VariantRowViewModel> Variants { get; }

    public IReadOnlyList<MovementRowViewModel> History { get; }

    public bool HasHistory { get; }
}
