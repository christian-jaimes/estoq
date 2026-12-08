using CommunityToolkit.Mvvm.ComponentModel;
using Estoq.App.Services;
using Estoq.App.ViewModels.Sales;
using Estoq.Core.Inventory;
using Estoq.Core.Movements;

namespace Estoq.App.ViewModels.Movements;

/// <summary>One row of the movements table, with every value already formatted for the current language.</summary>
public sealed partial class MovementRowViewModel : ObservableObject
{
    public MovementRowViewModel(MovementRecord movement, ILocalizer localizer, bool isAlternateRow, string? thumbnailFile = null, string initial = "")
    {
        ThumbnailFile = thumbnailFile;
        Initial = initial;
        Movement = movement;
        IsAlternateRow = isAlternateRow;
        var culture = localizer.Culture;

        Id = movement.Id;
        DateText = SaleRowViewModel.FormatDate(movement.At);
        KindText = KindWord(movement.Kind, localizer);
        KindBadge = KindOf(movement.Kind);
        ProductName = movement.ProductName;
        VariantText = string.Join(" · ", new[] { movement.Size, movement.Colour }.Where(part => !string.IsNullOrEmpty(part)));
        ColourHex = movement.ColourHex;
        HasSwatch = movement.ColourHex.Length > 0;
        UseDarkText = SwatchInk.UseDarkText(movement.ColourHex);
        IsIncoming = movement.Quantity > 0;
        QuantityText = FormatQuantity(movement.Quantity, culture);
        ReferenceText = movement.ReceiptNumber.Length > 0 ? movement.ReceiptNumber : "—";
        DescriptionText = movement.Description.Length > 0 ? movement.Description : "—";
        StaffText = movement.Staff.Length > 0 ? movement.Staff : "—";
    }

    public MovementRecord Movement { get; }

    /// <summary>True while this movement's detail is open: the row takes the gold tint.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Every second row is banded, as in every table (EqTableBandStyle).</summary>
    public bool IsAlternateRow { get; }

    public string Id { get; }

    public string DateText { get; }

    public string KindText { get; }

    /// <summary>The StatusBadge kind: "success", "warning", "danger" or "neutral".</summary>
    public string KindBadge { get; }

    public string ProductName { get; }

    /// <summary>Size and colour, for example "M · Olive"; empty for a one-size, colourless article.</summary>
    public string VariantText { get; }

    public bool HasVariant => VariantText.Length > 0;

    public string ColourHex { get; }

    /// <summary>The picture of the variant (or its product); null shows the placeholder letters.</summary>
    public string? ThumbnailFile { get; }

    public string Initial { get; }

    public bool HasColour => ColourHex.Length == 7;

    public bool HasSwatch { get; }

    public bool UseDarkText { get; }

    /// <summary>True when stock went up (the quantity shows in green), false when it went down (red).</summary>
    public bool IsIncoming { get; }

    public string QuantityText { get; }

    public string ReferenceText { get; }

    public string DescriptionText { get; }

    public string StaffText { get; }

    /// <summary>The words of a type in the app language.</summary>
    public static string KindWord(MovementKind kind, ILocalizer localizer) => localizer["Movements_Kind_" + kind];

    /// <summary>Stock that came in is green, stock lost or damaged is red, a return or a count correction is amber/neutral.</summary>
    public static string KindOf(MovementKind kind) => kind switch
    {
        MovementKind.Added or MovementKind.Found => "success",
        MovementKind.Return => "warning",
        MovementKind.Damaged or MovementKind.Lost => "danger",
        _ => "neutral",
    };

    /// <summary>"+20" or "−3" (a real minus sign), with the thousands separator of the language.</summary>
    public static string FormatQuantity(int quantity, System.Globalization.CultureInfo culture) =>
        quantity > 0 ? "+" + quantity.ToString("N0", culture) : quantity < 0 ? "−" + (-quantity).ToString("N0", culture) : "0";
}
