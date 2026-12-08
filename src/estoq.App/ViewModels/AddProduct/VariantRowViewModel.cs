using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.ViewModels.AddProduct;

/// <summary>One row of the Variants + Stock table.</summary>
public sealed partial class VariantRowViewModel : ObservableObject
{
    private readonly Action<VariantRowViewModel> _remove;

    public VariantRowViewModel(string? size, string? colour, string label, string? swatchHex, string sku, string barcode, string currencyCode, bool canSeeCostPrice,
        Action<VariantRowViewModel> remove)
    {
        Size = size;
        Colour = colour;
        Label = label;
        SwatchHex = swatchHex;
        SwatchBrush = Swatch.FromHex(swatchHex);
        Sku = sku;
        InternalBarcode = barcode;
        CurrencyCode = currencyCode;
        CanSeeCostPrice = canSeeCostPrice;
        _remove = remove;
    }

    public string? Size { get; }

    /// <summary>The size as it fits a small badge: short sizes as they are ("M", "42"), longer ones as initials ("One size" becomes "OS").</summary>
    public string SizeBadge => Badge(Size);

    public bool HasSizeBadge => SizeBadge.Length > 0;

    public static string Badge(string? size)
    {
        var text = size?.Trim() ?? string.Empty;
        if (text.Length <= 3)
        {
            return text;
        }

        var words = text.Split([' ', '-', '/'], StringSplitOptions.RemoveEmptyEntries);
        var initials = words.Length > 1 ? string.Concat(words.Select(w => char.ToUpperInvariant(w[0]))) : text[..3];
        return initials.Length > 3 ? initials[..3] : initials;
    }

    /// <summary>The stable colour value (English name), not the translated label.</summary>
    public string? Colour { get; }

    /// <summary>For example "White – S", in the app language.</summary>
    public string Label { get; }

    public string? SwatchHex { get; }

    public Brush? SwatchBrush { get; }

    public bool HasSwatch => SwatchHex is not null;

    public bool IsAlternateRow { get; set; }

    /// <summary>Edit mode: an existing variant. Its stock and presence cannot change here; only its prices can.</summary>
    public bool IsLocked { get; init; }

    public bool IsEditable => !IsLocked;

    /// <summary>Adding stock to an existing product: this existing variant's table total can go up from what is on hand, never below it.</summary>
    public bool AllowsReceiving { get; init; }

    /// <summary>The lowest total the stock field accepts: what is on hand when receiving, else zero.</summary>
    public int MinStock => AllowsReceiving ? OnHand : 0;

    /// <summary>An existing variant shows its stock as plain text, unless stock is being added to it.</summary>
    public bool ShowStockText => IsLocked && !AllowsReceiving;

    /// <summary>The stock stepper: new rows always, existing rows only while receiving.</summary>
    public bool ShowStockStepper => IsEditable || AllowsReceiving;

    /// <summary>Edit mode: an existing variant with nothing on hand is dimmed, unless stock is being added to it (then it is an active field).</summary>
    public double RowOpacity => IsLocked && !AllowsReceiving && OnHand <= 0 ? 0.5 : 1;

    public bool CanDecrease => OpeningStockUnits > MinStock;

    /// <summary>Receiving: the typed total is below what is on hand, which only a stock adjustment may do.</summary>
    public bool HasStockError => AllowsReceiving && OpeningStockUnits < OnHand;

    /// <summary>Set by the view once it has shaken the field for the current error, so typing on does not shake again.</summary>
    public bool StockErrorShown { get; set; }

    /// <summary>Edit mode: units on hand of an existing variant. A variant with stock cannot be removed until it is booked off.</summary>
    public int OnHand { get; init; }

    public string OnHandText => OnHand.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);

    public string InternalBarcode { get; }

    /// <summary>What the table shows: the real barcode of an existing variant, and "Assigned on save" for a new one, because the saved barcode comes from the variant identifier and variants without stock are not saved.</summary>
    public string BarcodeText => IsLocked ? InternalBarcode : Estoq.App.Services.Loc.Get("Add_BarcodeOnSave");

    public string CurrencyCode { get; }

    public bool CanSeeCostPrice { get; }

    public bool IsUpdatingDefaultPrices { get; private set; }

    public bool IsCostPriceCustomized { get; private set; }

    public bool IsSellingPriceCustomized { get; private set; }

    /// <summary>The generated SKU. It is read-only in the add-product form.</summary>
    public string Sku { get; }

    /// <summary>Editable opening stock text. Empty is allowed while editing and treated as zero when saved.</summary>
    [ObservableProperty]
    public partial string OpeningStockText { get; set; } = "0";

    partial void OnOpeningStockTextChanged(string value)
    {
        OnPropertyChanged(nameof(CanDecrease));
        OnPropertyChanged(nameof(HasStockError));
    }

    public int OpeningStockUnits => int.TryParse(OpeningStockText, out var units) ? Math.Clamp(units, 0, 1_000_000) : 0;

    [RelayCommand]
    private void DecreaseOpeningStock() => OpeningStockText = Math.Max(MinStock, OpeningStockUnits - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    [RelayCommand]
    private void IncreaseOpeningStock()
    {
        var units = string.IsNullOrWhiteSpace(OpeningStockText) ? 1 : Math.Min(1_000_000, OpeningStockUnits + 1);
        OpeningStockText = units.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>An optional variant-specific cost price; null inherits the product cost.</summary>
    [ObservableProperty]
    public partial string CostPriceText { get; set; } = string.Empty;

    /// <summary>An optional variant-specific selling price; null inherits the product price.</summary>
    [ObservableProperty]
    public partial string SellingPriceText { get; set; } = string.Empty;

    public void SetDefaultPrices(string costText, string sellingText)
    {
        IsUpdatingDefaultPrices = true;
        try
        {
            if (!IsCostPriceCustomized) CostPriceText = costText;
            if (!IsSellingPriceCustomized) SellingPriceText = sellingText;
        }
        finally { IsUpdatingDefaultPrices = false; }
    }

    public void MarkPriceCustomized(bool isCost)
    {
        if (isCost) IsCostPriceCustomized = true;
        else IsSellingPriceCustomized = true;
    }

    [RelayCommand]
    private void Remove() => _remove(this);

    public string Key => $"{Size}|{Colour}";
}
