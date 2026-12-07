namespace Estoq.Core.MasterData;

/// <summary>What one extra text field of a kind means in <see cref="MasterDraft"/>, in form order.</summary>
public enum MasterField
{
    None,
    Description,
    CountryOfOrigin,

    /// <summary>One of <see cref="MasterDataRules.PriceTiers"/>, chosen from a list.</summary>
    PriceTier,
    DefaultSupplier,
    Website,
    Hex,

    /// <summary>Worked out from the hex value (<see cref="ColorFamilies.FromHex"/>); shown, never typed.</summary>
    ColorFamily,
}

/// <summary>Which fields each kind has in the edit pop-up. One place, so the form, the table and the validation agree.</summary>
public static class MasterFields
{
    /// <summary>The meanings of <see cref="MasterDraft.Text1"/> to <see cref="MasterDraft.Text4"/> for <paramref name="kind"/>; unused slots are <see cref="MasterField.None"/>.</summary>
    public static IReadOnlyList<MasterField> For(MasterKind kind) => kind switch
    {
        MasterKind.ProductTypes => [MasterField.Description, MasterField.None, MasterField.None, MasterField.None],
        MasterKind.Brands => [MasterField.CountryOfOrigin, MasterField.PriceTier, MasterField.DefaultSupplier, MasterField.Website],
        MasterKind.Categories => [MasterField.Description, MasterField.None, MasterField.None, MasterField.None],
        MasterKind.Colors => [MasterField.Hex, MasterField.ColorFamily, MasterField.None, MasterField.None],
        MasterKind.Sizes => [MasterField.Description, MasterField.None, MasterField.None, MasterField.None],
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>True when the kind has a parent record: a size belongs to a product type; a product type has an optional default category.</summary>
    public static bool HasParent(MasterKind kind) => kind is MasterKind.Sizes or MasterKind.ProductTypes;

    /// <summary>True when the parent is required (sizes), false when it is optional (the default category of a product type).</summary>
    public static bool ParentRequired(MasterKind kind) => kind == MasterKind.Sizes;

    /// <summary>True for kinds that have an on/off flag besides the active switch (a product type "requires size").</summary>
    public static bool HasFlag(MasterKind kind) => kind == MasterKind.ProductTypes;

    /// <summary>True for kinds that have a code (everything but categories). It is generated from the name and cannot be edited.</summary>
    public static bool HasCode(MasterKind kind) => kind != MasterKind.Categories;

    /// <summary>True for kinds shown in a fixed order the user can rearrange (sizes, within their product type).</summary>
    public static bool IsOrdered(MasterKind kind) => kind == MasterKind.Sizes;
}
