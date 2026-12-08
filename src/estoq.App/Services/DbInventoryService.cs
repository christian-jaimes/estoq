using Estoq.UseCases.Security;
using Estoq.Core.Products;
using Estoq.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

public sealed class DbInventoryService(IAppDatabase database, IActorProvider actors) : IInventoryService
{
    // A full read happens at most this often (so a renamed brand or colour shows); in between only the products a sale or edit touched are read again.
    private static readonly TimeSpan FullLife = TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private Snapshot? _cache;

    private sealed record Snapshot(bool Costs, DateTime Stamp, int VariantCount, DateTime FullAt, Dictionary<string, InventoryProduct> Products);

    public IReadOnlyList<InventoryProduct> GetProducts()
    {
        using var context = database.Open();
        var showCosts = ActionGuard.CanSeeCosts(actors.Current);

        // The page and the top-bar search both read the whole catalogue. Stock changes stamp the variant (StockLedger), so two cheap lookups tell whether
        // anything changed; when something did, only the products involved are read again instead of all of them.
        var variantStamp = context.ProductVariants.AsNoTracking().OrderByDescending(v => v.UpdatedAt).Select(v => v.UpdatedAt).FirstOrDefault();
        var productStamp = context.Products.AsNoTracking().OrderByDescending(p => p.UpdatedAt).Select(p => p.UpdatedAt).FirstOrDefault();
        var stamp = variantStamp > productStamp ? variantStamp : productStamp;
        var count = context.ProductVariants.AsNoTracking().Count();

        Snapshot? previous;
        lock (_gate)
        {
            previous = _cache;
        }

        if (previous is not null && previous.Costs == showCosts && DateTime.UtcNow - previous.FullAt < FullLife && count >= previous.VariantCount)
        {
            if (previous.Stamp == stamp && previous.VariantCount == count)
            {
                return Ordered(previous.Products);
            }

            var changed = context.ProductVariants.AsNoTracking().Where(v => v.UpdatedAt > previous.Stamp).Select(v => v.ProductId)
                .Union(context.Products.AsNoTracking().Where(p => p.UpdatedAt > previous.Stamp).Select(p => p.ProductId))
                .ToList();
            var products = new Dictionary<string, InventoryProduct>(previous.Products);
            foreach (var id in changed)
            {
                products.Remove(CatalogQueries.Text(id));
            }

            foreach (var product in Load(context, showCosts, changed))
            {
                products[product.Id] = product;
            }

            Store(new Snapshot(showCosts, stamp, count, previous.FullAt, products));
            return Ordered(products);
        }

        var all = Load(context, showCosts, null).ToDictionary(product => product.Id);
        Store(new Snapshot(showCosts, stamp, count, DateTime.UtcNow, all));
        return Ordered(all);
    }

    private void Store(Snapshot snapshot)
    {
        lock (_gate)
        {
            _cache = snapshot;
        }
    }

    private static List<InventoryProduct> Ordered(Dictionary<string, InventoryProduct> products) =>
        [.. products.Values.OrderBy(product => CatalogQueries.Id(product.Id))];

    private static List<InventoryProduct> Load(EstoqDbContext context, bool showCosts, IReadOnlyCollection<int>? productIds)
    {
        // Inactive variants, and variants that never had stock, are not shown.
        var candidates = CatalogQueries.Variants(context);
        if (productIds is not null)
        {
            candidates = candidates.Where(row => productIds.Contains(row.Product.ProductId));
        }

        var rows = candidates
            .Where(row => row.Variant.IsActive && context.StockMovements.Any(m => m.VariantId == row.Variant.VariantId))
            .OrderBy(row => row.Product.ProductId).ThenBy(row => row.Variant.VariantId)
            .ToList();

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
                AppDatabase.Local(group.Select(row => row.Variant.UpdatedAt).Max()),
                variants,
                first.Product.Description ?? string.Empty,
                first.Variant.SupplierBarcode ?? string.Empty,
                group.Select(row => ProductBarcode.MainOf(row.Variant.InternalBarcode)).FirstOrDefault(main => main.Length > 0) ?? string.Empty));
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
