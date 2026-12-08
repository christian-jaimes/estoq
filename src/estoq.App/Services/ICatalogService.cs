namespace Estoq.App.Services;

/// <summary>A kind of product and the sizes it offers. No sizes means a one-size item.</summary>
public sealed record ProductTypeInfo(string Name, IReadOnlyList<string> Sizes, string Id = "", bool IsActive = true);

/// <summary>A seeded colour. <see cref="Key"/> is the exact <c>color_name</c> value; <see cref="Hex"/> is the swatch.</summary>
public sealed record ColourInfo(string Key, string Hex, bool IsQuickPick, string Family = "", bool IsActive = true);

/// <summary>A seeded size from the size master data.</summary>
public sealed record SizeInfo(string Name, int SortOrder, string ProductTypeId = "", bool IsActive = true);

/// <summary>A brand displayed by the product editor, with optional user-facing code metadata.</summary>
public sealed record BrandInfo(string Id, string Name, string SkuCode, bool IsActive);

/// <summary>One variant of a product about to be created.</summary>
public sealed record NewVariant(string? Size, string? Colour, string Sku, string InternalBarcode, int OpeningStock, decimal? SellingPrice = null, decimal? CostPrice = null);

/// <summary>
/// One picture in the final list of a product. <see cref="ImageId"/> names a stored picture that stays; <see cref="SourcePath"/> is a file the user
/// picked that is imported on save. Exactly one of them is set. <see cref="VariantSku"/> is the SKU of the variant the picture shows (null: the whole
/// product); <see cref="KeepVariant"/> leaves a stored picture's link untouched (a picture the pop-up could not show).
/// </summary>
public sealed record ImageChoice(string? ImageId, string? SourcePath, bool IsMain, string? VariantSku = null, bool KeepVariant = false);

/// <summary>Everything the Add product pop-up hands over on Save (docs/features/add-product.md).</summary>
public sealed record NewProduct(
    string ProductType,
    string Category,
    string Brand,
    string ModelLabel,
    string Name,
    string Description,
    string SupplierBarcode,
    decimal? CostPrice,
    decimal SellingPrice,
    IReadOnlyList<string> ImagePaths,
    IReadOnlyList<NewVariant> Variants,
    int MainImageIndex = 0,
    IReadOnlyList<string?>? ImageVariantSkus = null);

/// <summary>The new prices of one existing variant, by article id. A null cost leaves the cost unchanged.</summary>
public sealed record EditedVariant(string ArticleId, decimal SellingPrice, decimal? CostPrice);

/// <summary>
/// Everything the Add product pop-up hands over when it saves an existing product in edit mode. The original identity
/// (brand, product type, model label) says which product it is. Existing variants keep their stock (it changes only through
/// stock adjustments); variants can be added with opening stock and removed when they have none.
/// </summary>
public sealed record ProductEdit(
    string OriginalBrand,
    string OriginalProductType,
    string OriginalModelLabel,
    string ProductType,
    string Category,
    string Brand,
    string ModelLabel,
    string Name,
    string Description,
    string SupplierBarcode,
    bool UpdateCost,
    IReadOnlyList<EditedVariant> Variants,
    IReadOnlyList<NewVariant> NewVariants,
    IReadOnlyList<string> RemovedArticleIds,
    IReadOnlyList<ImageChoice>? Images = null,
    IReadOnlyList<StockReceipt>? Receipts = null);

/// <summary>Units received for an existing variant of a product being edited (recorded as an "add" stock movement).</summary>
public sealed record StockReceipt(string ArticleId, int Quantity);

/// <summary>One article (variant) created by a save: a row of the article dimension table and its opening stock.</summary>
public sealed record AddedArticle(string ArticleId, string Name, string? Size, string? Colour, string Sku, int OpeningStock, decimal? CostPrice, decimal SellingPrice, string Barcode = "");

/// <summary>
/// Master data and products for the Add product flow. The CSV implementation keeps master data and articles in the dummy data files;
/// the back end replaces it, and Save then creates the product and its variants in one transaction.
/// </summary>
public interface ICatalogService
{
    /// <summary>Currency code prices are entered in: the store's base currency.</summary>
    string DefaultCurrencyCode { get; }

    IReadOnlyList<ProductTypeInfo> ProductTypes { get; }

    IReadOnlyList<string> Categories { get; }

    IReadOnlyList<string> Brands { get; }

    IReadOnlyList<BrandInfo> BrandDetails { get; }

    IReadOnlyList<ColourInfo> Colours { get; }

    IReadOnlyList<SizeInfo> Sizes { get; }

    /// <summary>The products that exist, for the duplicate check.</summary>
    IReadOnlyList<Estoq.Core.Products.ExistingProduct> ExistingProducts { get; }

    /// <summary>The product that already has a variant with this barcode (supplier or internal), or null. A barcode is a pointer to the item, not proof of it: the owner decides.</summary>
    Estoq.Core.Products.ExistingProduct? FindProductByBarcode(string barcode);

    /// <summary>Every SKU in use, so generated and typed SKUs stay unique.</summary>
    IReadOnlySet<string> TakenSkus { get; }

    /// <summary>The next unused internal barcode sequence number.</summary>

    /// <summary>
    /// Creates the product and its variants, and any category, brand or product type that is new. Only variants with opening
    /// stock above zero are created; returns one <see cref="AddedArticle"/> for each.
    /// </summary>
    Task<IReadOnlyList<AddedArticle>> SaveAsync(NewProduct product);

    /// <summary>Updates the details and prices of an existing product and its variants. Manager and owner only.</summary>
    Task UpdateProductAsync(ProductEdit edit);

    /// <summary>Reads the master data lists again after the Master data page changed them.</summary>
    void Refresh();
}
