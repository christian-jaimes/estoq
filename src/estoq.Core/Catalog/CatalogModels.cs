namespace Estoq.Core.Catalog;

/// <summary>One variant as clients see it: colour, size and the selling price in the base currency. No cost, no stock.</summary>
/// <param name="InStock">Whether any units are on hand. Only used to filter ("In stock only"); the quantity itself never leaves the app.</param>
public sealed record CatalogVariant(string? Colour, string? Size, decimal BasePrice, bool InStock = true);

/// <summary>One product picture. <paramref name="Name"/> is the descriptive name without extension; <paramref name="RelativePath"/> is the master file under the images folder.</summary>
public sealed record CatalogImage(int ImageId, string Name, string RelativePath);

/// <summary>A product as the catalog shows it. Only public information: never cost, margin or stock levels.</summary>
public sealed record CatalogProduct(
    int ProductId,
    string Name,
    string Brand,
    int TypeId,
    string TypeName,
    int BrandId,
    string? Description,
    IReadOnlyList<CatalogVariant> Variants,
    IReadOnlyList<CatalogImage> Images);

/// <summary>The words printed on a product sheet, in the store language. They are part of the sheet's fingerprint, so a language change rewrites the sheets.</summary>
public sealed record CatalogLabels(string Brand, string Type, string Colour, string Size, string Price, string Variants, string Description)
{
    public static CatalogLabels English { get; } = new("Brand", "Type", "Colour", "Size", "Price", "Variants", "Description");
}

/// <summary>A folder level between the store folder and the product folders. The product folder itself is always last.</summary>
public enum CatalogLevel
{
    ProductType,
    Brand,
}

/// <summary>The owner's choices: which folder levels to use and in what order (top first), and whether to leave out what is not in stock.</summary>
public sealed record CatalogOptions(IReadOnlyList<CatalogLevel> Levels, bool InStockOnly = false)
{
    /// <summary>The original structure: store, product type, product.</summary>
    public static CatalogOptions Default { get; } = new([CatalogLevel.ProductType]);
}

/// <summary>Everything that decides what the catalog holds, read at the moment of the backup.</summary>
public sealed record CatalogSnapshot(
    string StoreName,
    IReadOnlyList<string> Currencies,
    IReadOnlyDictionary<string, decimal> RatesPerBase,
    string BaseCurrency,
    CatalogLabels Labels,
    IReadOnlyList<CatalogProduct> Products,
    CatalogOptions? Options = null);

public enum CatalogEntryKind
{
    Root,
    LevelFolder,
    ProductFolder,
    Sheet,
    Picture,
}

/// <summary>One folder or file the catalog should hold, identified by a stable key so a shared link survives renames and moves.</summary>
/// <param name="Key">Stable key: <c>root</c>, <c>f:t5/b3</c>, <c>p12</c>, <c>p12.pdf</c>, <c>i40</c>.</param>
/// <param name="ParentKey">Key of the folder it sits in; null for the root folder.</param>
/// <param name="Fingerprint">Changes whenever the content must be uploaded again; empty for folders.</param>
public sealed record CatalogNode(string Key, string? ParentKey, string Name, CatalogEntryKind Kind, string Fingerprint)
{
    public bool IsFolder => Kind is CatalogEntryKind.Root or CatalogEntryKind.LevelFolder or CatalogEntryKind.ProductFolder;
}

/// <summary>A folder or file already on Drive that belongs to the catalog (marked with the app's own properties).</summary>
public sealed record CatalogRemote(string Id, string Key, string? ParentId, string Name, string Fingerprint);
