namespace Estoq.App.Services;

/// <summary>One variant of a product as the inventory page shows it: a row of the article table with its stock on hand.</summary>
public sealed record InventoryVariant(
    string ArticleId,
    string Sku,
    string Barcode,
    string? Size,
    string? Colour,
    int OnHand,
    decimal SellingPrice,
    decimal CostPrice);

/// <summary>
/// A product (brand, product type and model label) with the variants that have stock history. <see cref="Barcode"/> is its main barcode
/// (empty when no variant has one yet).
/// </summary>
public sealed record InventoryProduct(
    string Id,
    string Name,
    string Code,
    string Category,
    string Brand,
    string Supplier,
    string ProductType,
    string ModelLabel,
    DateTime UpdatedAt,
    IReadOnlyList<InventoryVariant> Variants,
    string Description = "",
    string SupplierBarcode = "",
    string Barcode = "");

/// <summary>One stock movement. Sales and defects are negative; additions and found stock are positive.</summary>
public sealed record InventoryMovement(string MovementId, string ArticleId, string Type, int Quantity, string Location, DateTime CreatedAt);

/// <summary>
/// Products, variants and stock history for the Inventory page. The CSV implementation reads the dummy data
/// fixtures (the article dimension and the stock movement facts); the back end replaces it with the database.
/// </summary>
public interface IInventoryService
{
    /// <summary>
    /// Every product, read fresh so products added from the F2 pop-up appear. Variants that
    /// never had stock are not listed, and a product without a listed variant is left out.
    /// </summary>
    IReadOnlyList<InventoryProduct> GetProducts();

    /// <summary>The stock movements of every variant of a product, newest first.</summary>
    IReadOnlyList<InventoryMovement> GetMovements(string productId);

    /// <summary>The id of the product that has this article as a variant, or null when none does (for example a variant that never had stock).</summary>
    string? FindProductId(string articleId);

}
