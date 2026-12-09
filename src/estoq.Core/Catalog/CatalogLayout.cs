namespace Estoq.Core.Catalog;

/// <summary>A node of the catalog together with what it is made from, so the uploader knows what to render.</summary>
public sealed record CatalogEntry(CatalogNode Node, CatalogProduct? Product, CatalogImage? Image);

/// <summary>
/// Decides what the catalog holds: the store folder, the folder levels the owner chose (product type, brand, in any order), a folder per product, and in each product the pictures
/// (as JPG) plus one PDF sheet. Only products with at least one picture appear; a folder with no such product is not made. "In stock only" also drops variants without stock and products with none. Pure.
/// </summary>
public static class CatalogLayout
{
    public const string RootKey = "root";

    public static string ProductKey(int productId) => $"p{productId}";

    public static string SheetKey(int productId) => $"p{productId}.pdf";

    public static string PictureKey(int imageId) => $"i{imageId}";

    /// <summary>Key of a level folder: the ids of the path from the top, e.g. <c>f:t5</c> or <c>f:b3/t5</c>. A different order is a different folder.</summary>
    public static string LevelKey(string? parentKey, CatalogLevel level, int id) =>
        (parentKey is null or RootKey ? "f:" : parentKey + "/") + (level == CatalogLevel.ProductType ? "t" : "b") + id;

    /// <summary>The products the catalog shows, with in-stock filtering applied: only variants with stock when asked, and no product left without any.</summary>
    public static IReadOnlyList<CatalogProduct> Visible(CatalogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var inStockOnly = snapshot.Options?.InStockOnly == true;
        var result = new List<CatalogProduct>();
        foreach (var product in snapshot.Products)
        {
            if (product.Images.Count == 0)
            {
                continue;
            }

            if (!inStockOnly)
            {
                result.Add(product);
                continue;
            }

            var variants = product.Variants.Where(v => v.InStock).ToList();
            if (variants.Count > 0)
            {
                result.Add(product with { Variants = variants });
            }
        }

        return result;
    }

    /// <summary>The wanted catalog, parents before children, in a stable order (folders by name, pictures in their order).</summary>
    public static IReadOnlyList<CatalogEntry> Build(CatalogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var levels = (snapshot.Options?.Levels ?? CatalogOptions.Default.Levels).Distinct().ToList();
        var entries = new List<CatalogEntry>
        {
            new(new CatalogNode(RootKey, null, CatalogNaming.SafeName(snapshot.StoreName, "estoq catalog"), CatalogEntryKind.Root, string.Empty), null, null),
        };

        AddLevel(entries, snapshot, [.. Visible(snapshot)], levels, 0, RootKey);
        return entries;
    }

    private static void AddLevel(List<CatalogEntry> entries, CatalogSnapshot snapshot, List<CatalogProduct> products, List<CatalogLevel> levels, int depth, string parentKey)
    {
        if (depth == levels.Count)
        {
            AddProducts(entries, snapshot, products, parentKey);
            return;
        }

        var level = levels[depth];
        var groups = products
            .GroupBy(p => level == CatalogLevel.ProductType ? p.TypeId : p.BrandId)
            .Select(g => (Id: g.Key, Name: CatalogNaming.SafeName(level == CatalogLevel.ProductType ? g.First().TypeName : g.First().Brand, level == CatalogLevel.ProductType ? "Other" : "No brand"), Products: g.ToList()))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Id)
            .ToList();
        var names = CatalogNaming.MakeUnique([.. groups.Select(g => g.Name)]);
        for (var i = 0; i < groups.Count; i++)
        {
            var key = LevelKey(parentKey, level, groups[i].Id);
            entries.Add(new CatalogEntry(new CatalogNode(key, parentKey, names[i], CatalogEntryKind.LevelFolder, string.Empty), null, null));
            AddLevel(entries, snapshot, groups[i].Products, levels, depth + 1, key);
        }
    }

    private static void AddProducts(List<CatalogEntry> entries, CatalogSnapshot snapshot, List<CatalogProduct> products, string parentKey)
    {
        var ordered = products.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.ProductId).ToList();
        var folders = CatalogNaming.MakeUnique([.. ordered.Select(p => CatalogNaming.SafeName(p.Name, $"Product {p.ProductId}"))]);
        for (var p = 0; p < ordered.Count; p++)
        {
            var product = ordered[p];
            var folder = folders[p];
            var productKey = ProductKey(product.ProductId);
            entries.Add(new CatalogEntry(new CatalogNode(productKey, parentKey, folder, CatalogEntryKind.ProductFolder, string.Empty), product, null));
            entries.Add(new CatalogEntry(new CatalogNode(SheetKey(product.ProductId), productKey, folder + ".pdf", CatalogEntryKind.Sheet, SheetFingerprint(snapshot, product)), product, null));

            var pictureNames = CatalogNaming.MakeUnique([.. product.Images.Select((image, i) => CatalogNaming.SafeName(image.Name, $"{folder} {i + 1}"))]);
            for (var i = 0; i < product.Images.Count; i++)
            {
                var image = product.Images[i];
                entries.Add(new CatalogEntry(
                    new CatalogNode(PictureKey(image.ImageId), productKey, pictureNames[i] + ".jpg", CatalogEntryKind.Picture, CatalogNaming.Fingerprint("img", image.RelativePath)), product, image));
            }
        }
    }

    /// <summary>
    /// The sheet changes when anything it prints changes: the product's details, its prices (so a new exchange rate refreshes it), the words of the
    /// store language and which picture is first.
    /// </summary>
    public static string SheetFingerprint(CatalogSnapshot snapshot, CatalogProduct product)
    {
        var parts = new List<string?>
        {
            "sheet", snapshot.StoreName, product.Name, product.Brand, product.TypeName, product.Description, snapshot.BaseCurrency,
            snapshot.Labels.Brand, snapshot.Labels.Type, snapshot.Labels.Colour, snapshot.Labels.Size, snapshot.Labels.Price, snapshot.Labels.Variants, snapshot.Labels.Description,
            product.Images.Count > 0 ? product.Images[0].RelativePath : null,
        };
        foreach (var variant in product.Variants)
        {
            parts.Add(variant.Colour);
            parts.Add(variant.Size);
            parts.Add(CatalogPrices.Joined(variant.BasePrice, snapshot.BaseCurrency, snapshot.Currencies, snapshot.RatesPerBase));
        }

        return CatalogNaming.Fingerprint([.. parts]);
    }
}
