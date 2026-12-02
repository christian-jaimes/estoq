using System.Globalization;
using Estoq.Core.Inventory;
using Estoq.Core.Products;

namespace Estoq.App.Services;

/// <summary>
/// Inventory read from the development CSV fixtures: <c>dummy_article.csv</c> is the dimension, <c>dummy_stock_movements.csv</c>
/// the facts. Stock on hand is the sum of a variant's movements.
/// </summary>
public sealed class CsvInventoryService : IInventoryService
{
    private const string ArticleFile = "dummy_article.csv";
    private const string MovementFile = "dummy_stock_movements.csv";
    private const string BrandFile = "dummy_brands.csv";

    public IReadOnlyList<InventoryProduct> GetProducts()
    {
        var movements = LoadMovements();
        var onHand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lastMovement = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var movement in movements)
        {
            onHand[movement.ArticleId] = onHand.GetValueOrDefault(movement.ArticleId) + movement.Quantity;
            if (!lastMovement.TryGetValue(movement.ArticleId, out var last) || movement.CreatedAt > last)
            {
                lastMovement[movement.ArticleId] = movement.CreatedAt;
            }
        }

        var suppliers = CsvFile.Read(BrandFile)
            .Where(row => CsvFile.Get(row, "brand_name").Length > 0)
            .GroupBy(row => CsvFile.Get(row, "brand_name"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => CsvFile.Get(group.First(), "default_supplier"), StringComparer.OrdinalIgnoreCase);

        var products = new Dictionary<string, List<Dictionary<string, string>>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var article in CsvFile.Read(ArticleFile))
        {
            var id = CsvFile.Get(article, "article_id");
            if (id.Length == 0
                || (bool.TryParse(CsvFile.Get(article, "is_active"), out var active) && !active)
                || !onHand.ContainsKey(id))
            {
                // Inactive articles, and variants that never had stock, are not shown.
                continue;
            }

            var key = ProductKey(article);
            if (!products.TryGetValue(key, out var rows))
            {
                rows = [];
                products[key] = rows;
                order.Add(key);
            }

            rows.Add(article);
        }

        var result = new List<InventoryProduct>(order.Count);
        foreach (var key in order)
        {
            var rows = products[key];
            var first = rows[0];
            var brand = CsvFile.Get(first, "brand_name");
            var type = CsvFile.Get(first, "product_type");
            var model = CsvFile.Get(first, "model_label");
            var name = ProductNaming.GenerateName(brand, type, model);
            if (name.Length == 0)
            {
                name = CsvFile.Get(first, "article_name");
            }

            var variants = rows.Select(row => ToVariant(row, onHand)).ToList();
            var updated = rows.Select(row => lastMovement.GetValueOrDefault(CsvFile.Get(row, "article_id"))).Max();
            result.Add(new InventoryProduct(
                key,
                name,
                CommonCode(variants.Select(variant => variant.Sku).ToList()),
                CsvFile.Get(first, "category_name"),
                brand,
                suppliers.GetValueOrDefault(brand) ?? string.Empty,
                type,
                model,
                updated,
                variants,
                CsvFile.Get(first, "article_description"),
                CsvFile.Get(first, "supplier_barcode")));
        }

        return result;
    }

    public string? FindProductId(string articleId) =>
        GetProducts().FirstOrDefault(product => product.Variants.Any(variant => variant.ArticleId == articleId))?.Id;

    public IReadOnlyList<InventoryMovement> GetMovements(string productId)
    {
        var product = GetProducts().FirstOrDefault(item => item.Id == productId);
        if (product is null)
        {
            return [];
        }

        var articles = product.Variants.Select(variant => variant.ArticleId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return LoadMovements()
            .Where(movement => articles.Contains(movement.ArticleId))
            .OrderByDescending(movement => movement.CreatedAt)
            .ThenByDescending(movement => movement.MovementId, StringComparer.Ordinal)
            .ToList();
    }

    private static InventoryVariant ToVariant(Dictionary<string, string> row, Dictionary<string, int> onHand)
    {
        var id = CsvFile.Get(row, "article_id");
        return new InventoryVariant(
            id,
            CsvFile.Get(row, "sku"),
            CsvFile.Get(row, "supplier_barcode"),
            NullIfEmpty(CsvFile.Get(row, "size")),
            NullIfEmpty(CsvFile.Get(row, "color")),
            onHand.GetValueOrDefault(id),
            ParseMoney(CsvFile.Get(row, "retail_selling_price")),
            ParseMoney(CsvFile.Get(row, "standard_cost_price")));
    }

    private static List<InventoryMovement> LoadMovements()
    {
        var result = new List<InventoryMovement>();
        foreach (var row in CsvFile.Read(MovementFile))
        {
            if (!int.TryParse(CsvFile.Get(row, "stock_quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity))
            {
                continue;
            }

            DateTime.TryParseExact(CsvFile.Get(row, "created_at"), "dd-MM-yy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var created);
            result.Add(new InventoryMovement(
                CsvFile.Get(row, "movement_id"),
                CsvFile.Get(row, "article_id"),
                CsvFile.Get(row, "movement_type"),
                quantity,
                CsvFile.Get(row, "location_code"),
                created));
        }

        return result;
    }

    private static string ProductKey(Dictionary<string, string> article)
    {
        var model = ProductNaming.Key(CsvFile.Get(article, "model_label"));
        if (model.Length == 0)
        {
            // Without a model label there is nothing to group on: the article is its own product.
            return CsvFile.Get(article, "article_id");
        }

        return $"{ProductNaming.Key(CsvFile.Get(article, "brand_name"))}|{ProductNaming.Key(CsvFile.Get(article, "product_type"))}|{model}";
    }

    /// <summary>The leading SKU segments every variant shares ("BOSS-DSH"), or the first SKU when they share none.</summary>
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

    private static decimal ParseMoney(string text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0m;

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;
}
