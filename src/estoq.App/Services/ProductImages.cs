using System.Globalization;
using Estoq.Core.Products;
using Estoq.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>One stored picture of a product, with full file paths ready for an image source. <see cref="ImageId"/> identifies the row.</summary>
public sealed record ProductImageInfo(string ImageId, string MasterFile, string ThumbnailFile, bool IsMain, string? VariantSku = null);

/// <summary>
/// Where screens find product pictures (docs/features/add-product.md, "Product images"). Lists and the cart ask for the main thumbnail, the pop-up
/// and the detail card for the master. A path is returned without checking the file: an image that is missing (a restore without its files) fails to
/// load and the screen shows the first-letter placeholder.
/// </summary>
public interface IProductImages
{
    /// <summary>Full path of the main thumbnail of a product, or null when it has no picture.</summary>
    string? ThumbnailOfProduct(string productId);

    /// <summary>Full path of the main thumbnail of the product that has this article, or null.</summary>
    string? ThumbnailOfVariant(string articleId);

    /// <summary>The placeholder letters of the product that has this article: brand and model label initials (empty when unknown).</summary>
    string InitialOfVariant(string articleId);

    /// <summary>The colour of the article as a hex value (for example "#1A2B3C"), or null when it has none.</summary>
    string? ColourHexOfVariant(string articleId);

    /// <summary>Full path of the main full-size picture of a product, or null.</summary>
    string? MasterOfProduct(string productId);

    /// <summary>Every picture of a product in display order.</summary>
    IReadOnlyList<ProductImageInfo> List(string productId);

    /// <summary>Forgets what was read; called after pictures were saved or removed.</summary>
    void Invalidate();
}

public sealed class DbProductImages(IAppDatabase database, IProductImageStore store) : IProductImages
{
    private readonly object _gate = new();
    private Dictionary<int, (string Master, string Thumbnail)>? _main;
    private Dictionary<int, string>? _thumbnailOfVariant;
    private readonly Dictionary<int, int> _productOfVariant = [];
    private readonly Dictionary<int, string> _initialOfVariant = [];
    private readonly Dictionary<int, string?> _hexOfVariant = [];

    public string? ThumbnailOfProduct(string productId) =>
        Main().TryGetValue(CatalogQueries.Id(productId), out var main) ? store.Resolve(main.Thumbnail) : null;

    public string? MasterOfProduct(string productId) =>
        Main().TryGetValue(CatalogQueries.Id(productId), out var main) ? store.Resolve(main.Master) : null;

    public string? ThumbnailOfVariant(string articleId)
    {
        var variantId = CatalogQueries.Id(articleId);
        int productId;
        lock (_gate)
        {
            if (!_productOfVariant.TryGetValue(variantId, out productId))
            {
                using var context = database.Open();
                productId = context.ProductVariants.AsNoTracking().Where(v => v.VariantId == variantId).Select(v => v.ProductId).FirstOrDefault();
                _productOfVariant[variantId] = productId;
            }
        }

        if (productId == 0)
        {
            return null;
        }

        // A picture linked to this very variant wins over the product's main picture.
        Main();
        string? linked;
        lock (_gate)
        {
            linked = _thumbnailOfVariant is not null && _thumbnailOfVariant.TryGetValue(variantId, out var relative) ? relative : null;
        }

        return linked is not null ? store.Resolve(linked) : ThumbnailOfProduct(productId.ToString(CultureInfo.InvariantCulture));
    }

    public string? ColourHexOfVariant(string articleId)
    {
        var variantId = CatalogQueries.Id(articleId);
        lock (_gate)
        {
            if (_hexOfVariant.TryGetValue(variantId, out var cached))
            {
                return cached;
            }

            using var context = database.Open();
            var hex = (from v in context.ProductVariants.AsNoTracking()
                       join k in context.Colors.AsNoTracking() on v.ColorId equals k.ColorId
                       where v.VariantId == variantId
                       select k.HexCode).FirstOrDefault();
            _hexOfVariant[variantId] = hex;
            return hex;
        }
    }

    public string InitialOfVariant(string articleId)
    {
        var variantId = CatalogQueries.Id(articleId);
        lock (_gate)
        {
            if (_initialOfVariant.TryGetValue(variantId, out var cached))
            {
                return cached;
            }

            using var context = database.Open();
            var names = (from v in context.ProductVariants.AsNoTracking()
                         join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
                         join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
                         where v.VariantId == variantId
                         select new { b.BrandName, p.ModelLabel, p.ProductName }).FirstOrDefault();
            var initial = names is null ? string.Empty : ViewModels.Inventory.ProductInitials.Of(names.BrandName, names.ModelLabel, names.ProductName);
            _initialOfVariant[variantId] = initial;
            return initial;
        }
    }

    public IReadOnlyList<ProductImageInfo> List(string productId)
    {
        var id = CatalogQueries.Id(productId);
        using var context = database.Open();
        var skuOfVariant = context.ProductVariants.AsNoTracking().Where(v => v.ProductId == id).Select(v => new { v.VariantId, v.Sku }).ToList()
            .ToDictionary(v => v.VariantId, v => v.Sku);
        return [.. context.ProductImages.AsNoTracking().Where(i => i.ProductId == id).OrderBy(i => i.SortOrder).ThenBy(i => i.ProductImageId).ToList()
            .Select(i => new { Image = i, Master = store.Resolve(i.ImagePath), Thumbnail = store.Resolve(i.ThumbnailPath) })
            .Where(i => i.Master is not null && i.Thumbnail is not null)
            .Select(i => new ProductImageInfo(CatalogQueries.Text(i.Image.ProductImageId), i.Master!, i.Thumbnail!, i.Image.IsMain,
                i.Image.VariantId is { } linkedVariant && skuOfVariant.TryGetValue(linkedVariant, out var sku) ? sku : null))];
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _main = null;
            _thumbnailOfVariant = null;
            _initialOfVariant.Clear();
        }
    }

    private Dictionary<int, (string Master, string Thumbnail)> Main()
    {
        lock (_gate)
        {
            if (_main is not null)
            {
                return _main;
            }

            using var context = database.Open();
            var rows = context.ProductImages.AsNoTracking().Where(i => i.IsMain).Select(i => new { i.ProductId, i.ImagePath, i.ThumbnailPath }).ToList();
            _main = rows.GroupBy(r => r.ProductId).ToDictionary(g => g.Key, g => (g.First().ImagePath, g.First().ThumbnailPath));
            _thumbnailOfVariant = context.ProductImages.AsNoTracking().Where(i => i.VariantId != null).OrderBy(i => i.SortOrder)
                .Select(i => new { VariantId = i.VariantId!.Value, i.ThumbnailPath }).ToList()
                .GroupBy(i => i.VariantId).ToDictionary(g => g.Key, g => g.First().ThumbnailPath);
            return _main;
        }
    }
}
