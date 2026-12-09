using Estoq.Core.Catalog;
using Estoq.Core.Products;
using Estoq.Infrastructure.Backup;
using Estoq.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Catalog;

/// <summary>The store-wide values the catalog needs that live outside the product tables: the name, the currencies in use and the current rates.</summary>
public sealed record CatalogStoreInfo(string StoreName, string BaseCurrency, IReadOnlyList<string> Currencies, IReadOnlyDictionary<string, decimal> RatesPerBase, CatalogLabels Labels);

/// <summary>Where the catalog's content comes from.</summary>
public interface ICatalogSource
{
    /// <summary>Reads the products with pictures, as they are now.</summary>
    CatalogSnapshot Load();

    /// <summary>Full path of a product picture, or null when it is unsafe or missing.</summary>
    string? ResolveImage(string relativePath);
}

/// <summary>
/// Reads the catalog from the database and the pictures folder. Only active products with at least one picture file on disk, only active variants,
/// and only public columns: cost and margin are never selected, and stock is read only as a yes/no for the "In stock only" filter.
/// </summary>
public sealed class DbCatalogSource(Func<EstoqDbContext> open, string imagesFolder, Func<CatalogStoreInfo> storeInfo) : ICatalogSource
{
    public CatalogSnapshot Load()
    {
        var store = storeInfo();
        using var context = open();

        var images = context.ProductImages.AsNoTracking()
            .OrderBy(i => i.ProductId).ThenByDescending(i => i.IsMain).ThenBy(i => i.SortOrder).ThenBy(i => i.ProductImageId)
            .Select(i => new { i.ProductImageId, i.ProductId, i.ImagePath, i.ImageName })
            .ToList()
            .Where(i => ResolveImage(i.ImagePath) is not null)
            .GroupBy(i => i.ProductId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var products = (from p in context.Products.AsNoTracking()
                        join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
                        join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
                        where p.IsActive
                        select new { p.ProductId, p.ProductName, p.Description, p.SellingPrice, t.ProductTypeId, t.TypeName, b.BrandId, b.BrandName })
            .ToList()
            .Where(p => images.ContainsKey(p.ProductId))
            .ToList();

        var variants = (from v in context.ProductVariants.AsNoTracking()
                        join s in context.Sizes.AsNoTracking() on v.SizeId equals s.SizeId into sizes
                        from s in sizes.DefaultIfEmpty()
                        join c in context.Colors.AsNoTracking() on v.ColorId equals c.ColorId into colours
                        from c in colours.DefaultIfEmpty()
                        where v.IsActive
                        select new { v.ProductId, v.VariantId, Size = s == null ? null : s.SizeName, Colour = c == null ? null : c.ColorName, v.SellingPrice, InStock = v.OnHandQuantity > 0 })
            .ToList()
            .GroupBy(v => v.ProductId)
            .ToDictionary(g => g.Key, g => g.OrderBy(v => v.VariantId).ToList());

        var result = new List<CatalogProduct>();
        foreach (var p in products)
        {
            var productPrice = Scaled.ToDecimal(p.SellingPrice);
            var rows = variants.TryGetValue(p.ProductId, out var found)
                ? [.. found.Select(v => new CatalogVariant(v.Colour, v.Size, v.SellingPrice is { } own ? Scaled.ToDecimal(own) : productPrice, v.InStock))]
                : new List<CatalogVariant>();
            if (rows.Count == 0)
            {
                rows.Add(new CatalogVariant(null, null, productPrice, InStock: false));
            }

            var pictures = images[p.ProductId]
                .Select((i, index) => new CatalogImage(i.ProductImageId, string.IsNullOrWhiteSpace(i.ImageName) ? $"{p.ProductName} {index + 1}" : i.ImageName, i.ImagePath))
                .ToList();
            result.Add(new CatalogProduct(p.ProductId, p.ProductName, p.BrandName, p.ProductTypeId, p.TypeName, p.BrandId, string.IsNullOrWhiteSpace(p.Description) ? null : p.Description.Trim(), rows, pictures));
        }

        return new CatalogSnapshot(store.StoreName, store.Currencies, store.RatesPerBase, store.BaseCurrency, store.Labels, result);
    }

    public string? ResolveImage(string relativePath)
    {
        if (!ProductImageRules.IsSafeRelative(relativePath))
        {
            return null;
        }

        var full = Path.Combine(imagesFolder, relativePath.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(full) ? full : null;
    }
}

/// <summary>One optional folder level in the owner's table: whether it is used, in the order the table shows them.</summary>
public sealed record CatalogLevelSetting(CatalogLevel Level, bool IsOn);

/// <summary>Turns the stored choices into <see cref="CatalogOptions"/> and back. Unknown or missing names fall back to the defaults, so a damaged file never breaks a sync.</summary>
public static class CatalogSettingsMapper
{
    public static IReadOnlyList<CatalogLevelSetting> Levels(BackupState state)
    {
        var order = state.CatalogOrder
            .Select(name => Enum.TryParse<CatalogLevel>(name, out var level) ? (CatalogLevel?)level : null)
            .OfType<CatalogLevel>()
            .Distinct()
            .ToList();
        foreach (var level in Enum.GetValues<CatalogLevel>().Where(l => !order.Contains(l)))
        {
            order.Add(level);
        }

        return [.. order.Select(level => new CatalogLevelSetting(level, !state.CatalogLevelsOff.Contains(level.ToString())))];
    }

    public static CatalogOptions Options(BackupState state) =>
        new([.. Levels(state).Where(l => l.IsOn).Select(l => l.Level)], state.CatalogInStockOnly);

    public static void Apply(BackupState state, IReadOnlyList<CatalogLevelSetting> levels)
    {
        state.CatalogOrder = [.. levels.Select(l => l.Level.ToString())];
        state.CatalogLevelsOff = [.. levels.Where(l => !l.IsOn).Select(l => l.Level.ToString())];
    }
}
