using System.Globalization;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>A variant with everything the screens show about it.</summary>
internal sealed class VariantRow
{
    // An object initialiser (not a constructor) so a Where over a row can reach Variant, Product and the rest: EF Core translates member access through initialisers only.
    public required ProductVariant Variant { get; init; }

    public required Product Product { get; init; }

    public required string Brand { get; init; }

    public string? Supplier { get; init; }

    public required string TypeName { get; init; }

    public string? Category { get; init; }

    public string? Size { get; init; }

    public string? Colour { get; init; }

    public string? Hex { get; init; }

    public int Id => Variant.VariantId;

    public string ArticleId => Variant.VariantId.ToString(CultureInfo.InvariantCulture);

    public long SellingPrice => Variant.SellingPrice ?? Product.SellingPrice;

    public long CostPrice => Variant.CostPrice ?? Product.CostPrice;

    /// <summary>The code a scanner reads: the supplier's, else the internal one.</summary>
    public string Barcode => Variant.SupplierBarcode ?? Variant.InternalBarcode ?? string.Empty;

    /// <summary>"Olive / XXL", as shown under a name on receipts.</summary>
    public string VariantText => string.Join(" / ", new[] { Colour, Size }.Where(part => !string.IsNullOrWhiteSpace(part)));
}

internal static class CatalogQueries
{
    public static IQueryable<VariantRow> Variants(EstoqDbContext context) =>
        from v in context.ProductVariants.AsNoTracking()
        join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
        join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
        join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
        join c in context.Categories.AsNoTracking() on p.CategoryId equals c.CategoryId into categories
        from c in categories.DefaultIfEmpty()
        join s in context.Sizes.AsNoTracking() on v.SizeId equals s.SizeId into sizes
        from s in sizes.DefaultIfEmpty()
        join k in context.Colors.AsNoTracking() on v.ColorId equals k.ColorId into colours
        from k in colours.DefaultIfEmpty()
        select new VariantRow
        {
            Variant = v,
            Product = p,
            Brand = b.BrandName,
            Supplier = b.DefaultSupplier,
            TypeName = t.TypeName,
            Category = c == null ? null : c.CategoryName,
            Size = s == null ? null : s.SizeName,
            Colour = k == null ? null : k.ColorName,
            Hex = k == null ? null : k.HexCode,
        };

    /// <summary>The integer id behind an article id text (screens hold ids as opaque text), or 0 when it is not one.</summary>
    public static int Id(string? articleId) =>
        int.TryParse(articleId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public static string Text(int id) => id.ToString(CultureInfo.InvariantCulture);

    public static decimal Money(long stored) => Scaled.ToDecimal(stored);

    /// <summary>The store's default location, else the first one, else none.</summary>
    public static int? DefaultLocationId(EstoqDbContext context, IStoreSettingsTable store)
    {
        var code = store.Value(StoreKeys.DefaultLocation);
        if (code.Length > 0)
        {
            var id = context.Locations.Where(l => l.LocationCode == code).Select(l => (int?)l.LocationId).FirstOrDefault();
            if (id is not null)
            {
                return id;
            }
        }

        return context.Locations.OrderByDescending(l => l.IsDefault).ThenBy(l => l.LocationId).Select(l => (int?)l.LocationId).FirstOrDefault();
    }
}
