using CommunityToolkit.Mvvm.ComponentModel;
using Estoq.App.Services;
using Estoq.Core.MasterData;
using Microsoft.UI.Xaml;

namespace Estoq.App.ViewModels.MasterData;

/// <summary>Resource key part of each kind ("ProductTypes", "Brands"...), shared by the band, the buttons and the pop-ups.</summary>
internal static class MasterKeys
{
    public static string Of(MasterKind kind) => kind.ToString();

    /// <summary>Material Symbols code point of the band and its empty state (only glyphs in the shipped icon font).</summary>
    public static string Glyph(MasterKind kind) => kind switch
    {
        MasterKind.ProductTypes => "",
        MasterKind.Brands => "",
        MasterKind.Categories => "",
        MasterKind.Colors => "",
        _ => "",
    };

    /// <summary>A brand's price tier in the app language; a value that is not one of the tiers is shown as stored.</summary>
    public static string TierLabel(string value, ILocalizer localizer) =>
        Estoq.Core.MasterData.MasterDataRules.PriceTiers.Any(tier => string.Equals(tier, value, StringComparison.OrdinalIgnoreCase))
            ? localizer["MasterData_Tier_" + value.Replace(" ", string.Empty).Replace("-", string.Empty)]
            : value;

    /// <summary>"Used by 3 products, 2 sizes", or "Not used yet".</summary>
    public static string Usage(MasterRecord record, ILocalizer localizer)
    {
        var parts = new List<string>();
        if (record.LinkedCount > 0)
        {
            var noun = record.Kind is MasterKind.Colors or MasterKind.Sizes ? "Variant" : "Product";
            parts.Add(Plural(localizer, noun, record.LinkedCount));
        }

        if (record.SecondaryCount > 0)
        {
            parts.Add(Plural(localizer, record.Kind == MasterKind.ProductTypes ? "Size" : "Type", record.SecondaryCount));
        }

        return parts.Count == 0 ? localizer["MasterData_Usage_None"] : string.Join(", ", parts);
    }

    private static string Plural(ILocalizer localizer, string noun, int count) => count == 1
        ? localizer[$"MasterData_Usage_{noun}_One"]
        : localizer.Format($"MasterData_Usage_{noun}_Many", count.ToString("N0", localizer.Culture));
}

/// <summary>
/// The headers and widths of the table for the selected kind. Every row shares the one instance, so switching bands rewrites the
/// columns of the header and of every row at once. Unused columns have width 0.
/// </summary>
public sealed partial class MasterLayout : ObservableObject
{
    [ObservableProperty]
    public partial string HeaderA { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HeaderB { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HeaderC { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HeaderLinked { get; set; } = string.Empty;

    [ObservableProperty]
    public partial GridLength WidthA { get; set; } = new(0);

    [ObservableProperty]
    public partial GridLength WidthB { get; set; } = new(0);

    [ObservableProperty]
    public partial GridLength WidthC { get; set; } = new(0);

    /// <summary>Colors draw their swatch in front of the name.</summary>
    [ObservableProperty]
    public partial bool HasSwatch { get; set; }

    /// <summary>Sizes sorted by Order show the move up and down arrows.</summary>
    [ObservableProperty]
    public partial bool ShowOrder { get; set; }

    public void Apply(MasterKind kind, ILocalizer l)
    {
        string H(string key) => l["MasterData_Col_" + key];
        (HeaderA, HeaderB, HeaderC, WidthA, WidthB, WidthC) = kind switch
        {
            MasterKind.ProductTypes => (H("Code"), H("DefaultCategory"), string.Empty, Px(100), Px(220), Px(0)),
            MasterKind.Brands => (H("Code"), H("Country"), H("PriceTier"), Px(100), Px(160), Px(140)),
            MasterKind.Categories => (H("Description"), string.Empty, string.Empty, Px(420), Px(0), Px(0)),
            MasterKind.Colors => (H("Code"), H("Hex"), H("Family"), Px(100), Px(110), Px(150)),
            _ => (H("ProductType"), H("Code"), H("Order"), Px(180), Px(100), Px(90)),
        };
        HeaderLinked = H(kind is MasterKind.Colors or MasterKind.Sizes ? "Variants" : "Products");
        HasSwatch = kind == MasterKind.Colors;
    }

    private static GridLength Px(double value) => new(value);
}

/// <summary>One row of the table. Read-only apart from the selection highlight.</summary>
public sealed partial class MasterRowViewModel : ObservableObject
{
    public MasterRowViewModel(MasterRecord record, MasterLayout layout, ILocalizer localizer, bool isAlternate)
    {
        Record = record;
        Layout = layout;
        IsAlternateRow = isAlternate;
        (CellA, CellB, CellC) = record.Kind switch
        {
            MasterKind.ProductTypes => (record.Code, record.ParentName, string.Empty),
            MasterKind.Brands => (record.Code, record.Text1, MasterKeys.TierLabel(record.Text2, localizer)),
            MasterKind.Categories => (record.Text1, string.Empty, string.Empty),
            MasterKind.Colors => (record.Code, record.Text1, record.Text2),
            _ => (record.ParentName, record.Code, record.SortOrder.ToString("N0", localizer.Culture)),
        };
        LinkedText = record.LinkedCount.ToString("N0", localizer.Culture);
        StatusText = localizer[record.IsActive ? "Status_Active" : "Status_Inactive"];
        var usage = MasterKeys.Usage(record, localizer);
        RemoveToolTip = record.CanRemove ? localizer["MasterData_Delete"] : localizer.Format("MasterData_DeleteBlocked", usage);
    }

    public MasterRecord Record { get; }

    public MasterLayout Layout { get; }

    public int Id => Record.Id;

    public string Name => Record.Name;

    public string CellA { get; }

    public string CellB { get; }

    public string CellC { get; }

    public string LinkedText { get; }

    public string StatusText { get; }

    /// <summary>Badge colour kind: success when active, neutral when switched off.</summary>
    public string StatusKind => Record.IsActive ? "success" : "neutral";

    public string Hex => Record.Kind == MasterKind.Colors ? Record.Text1 : string.Empty;

    public bool HasSwatch => Record.Kind == MasterKind.Colors && Hex.Length > 0;

    public bool IsAlternateRow { get; }

    /// <summary>False while products, variants or other master data use the record: the trash icon is dimmed and explains why.</summary>
    public bool CanRemove => Record.CanRemove;

    public string RemoveToolTip { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }
}

/// <summary>One selector band of the top row: label, how many records are active and whether it is the selected one.</summary>
public sealed partial class MasterBandViewModel(MasterKind kind, ILocalizer localizer) : ObservableObject
{
    public MasterKind Kind { get; } = kind;

    public string Label => localizer["MasterData_Band_" + MasterKeys.Of(Kind)];

    public string Glyph => MasterKeys.Glyph(Kind);

    /// <summary>The number of active records, the big figure of the band.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = "—";

    /// <summary>"12 active", for the tooltip.</summary>
    [ObservableProperty]
    public partial string CountToolTip { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public void SetCount(int count)
    {
        CountText = count.ToString("N0", localizer.Culture);
        CountToolTip = localizer.Format(Kind is MasterKind.Categories or MasterKind.Sizes ? "MasterData_BandActiveF" : "MasterData_BandActive", CountText);
    }

    public void RefreshStrings() => OnPropertyChanged(nameof(Label));
}
