using Estoq.UseCases.Security;
using Estoq.Core.Products;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

public sealed class DbInventoryService(IAppDatabase database, IActorProvider actors) : IInventoryService
{
    public IReadOnlyList<InventoryProduct> GetProducts()
    {
        using var context = database.Open();
        var showCosts = ActionGuard.CanSeeCosts(actors.Current);

        // Inactive variants, and variants that never had stock, are not shown.
        var rows = CatalogQueries.Variants(context)
            .Where(row => row.Variant.IsActive && context.StockMovements.Any(m => m.VariantId == row.Variant.VariantId))
            .OrderBy(row => row.Product.ProductId).ThenBy(row => row.Variant.VariantId)
            .ToList();
        var lastMovement = context.StockMovements.AsNoTracking()
            .GroupBy(m => m.VariantId)
            .Select(group => new { VariantId = group.Key, At = group.Max(m => m.CreatedAt) })
            .ToDictionary(item => item.VariantId, item => item.At);

        var result = new List<InventoryProduct>();
        foreach (var group in rows.GroupBy(row => row.Product.ProductId))
        {
            var first = group.First();
            var variants = group.Select(row => new InventoryVariant(
                row.ArticleId,
                row.Variant.Sku,
                row.Barcode,
                row.Size,
                row.Colour,
                row.Variant.OnHandQuantity,
                CatalogQueries.Money(row.SellingPrice),
                showCosts ? CatalogQueries.Money(row.CostPrice) : 0m)).ToList();
            var name = ProductNaming.GenerateName(first.Brand, first.TypeName, first.Product.ModelLabel);
            result.Add(new InventoryProduct(
                CatalogQueries.Text(first.Product.ProductId),
                name.Length > 0 ? name : first.Product.ProductName,
                CommonCode([.. variants.Select(variant => variant.Sku)]),
                first.Category ?? string.Empty,
                first.Brand,
                first.Supplier ?? string.Empty,
                first.TypeName,
                first.Product.ModelLabel ?? string.Empty,
                AppDatabase.Local(group.Select(row => lastMovement.GetValueOrDefault(row.Id)).Max()),
                variants,
                first.Product.Description ?? string.Empty,
                first.Variant.SupplierBarcode ?? string.Empty));
        }

        return result;
    }

    public string? FindProductId(string articleId)
    {
        var id = CatalogQueries.Id(articleId);
        using var context = database.Open();
        var productId = context.ProductVariants.AsNoTracking().Where(v => v.VariantId == id).Select(v => (int?)v.ProductId).FirstOrDefault();
        return productId is null ? null : CatalogQueries.Text(productId.Value);
    }

    public IReadOnlyList<InventoryMovement> GetMovements(string productId)
    {
        var id = CatalogQueries.Id(productId);
        using var context = database.Open();
        var rows = (from m in context.StockMovements.AsNoTracking()
                    join v in context.ProductVariants.AsNoTracking() on m.VariantId equals v.VariantId
                    join l in context.Locations.AsNoTracking() on m.LocationId equals l.LocationId into locations
                    from l in locations.DefaultIfEmpty()
                    where v.ProductId == id
                    orderby m.CreatedAt descending, m.MovementId descending
                    select new { m.MovementId, m.VariantId, m.MovementType, m.ChangeQuantity, Location = l == null ? string.Empty : l.LocationCode, m.CreatedAt })
            .ToList();
        return [.. rows.Select(row => new InventoryMovement(
            row.MovementId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            CatalogQueries.Text(row.VariantId),
            row.MovementType,
            row.ChangeQuantity,
            row.Location,
            AppDatabase.Local(row.CreatedAt)))];
    }

    /// <summary>The part of the SKUs all variants share ("BOSS-DSH-OLI"), else the first SKU.</summary>
    internal static string CommonCode(IReadOnlyList<string> skus)
    {
        if (skus.Count == 0)
        {
            return string.Empty;
        }

        if (skus.Count == 1)
        {
            return skus[0];
        }

        var parts = skus.Select(sku => sku.Split('-')).ToList();
        var shared = new List<string>();
        for (var index = 0; index < parts[0].Length; index++)
        {
            var segment = parts[0][index];
            if (parts.Any(other => index >= other.Length || !string.Equals(other[index], segment, StringComparison.OrdinalIgnoreCase)))
            {
                break;
            }

            shared.Add(segment);
        }

        return shared.Count == 0 ? skus[0] : string.Join('-', shared);
    }
}
