using System.Globalization;
using Estoq.Core.Dashboard;

namespace Estoq.App.Services;

/// <summary>
/// Dashboard data from the dummy tables: <c>dummy_article.csv</c> (dimension) and <c>dummy_stock_movements.csv</c> (fact).
/// A "sale" movement is a sold line and a "return" movement a returned line; lines sharing a receipt number are one transaction,
/// and a movement logged without a receipt counts as a transaction of its own.
/// The seller of a line is the person on the movement (staff_id), named from the staff table; a cashier's dashboard shows only their own lines.
/// </summary>
internal sealed class CsvDashboardService : IDashboardService
{
    private const string MovementDateFormat = "dd-MM-yy HH:mm";

    private readonly IStaffRepository _staff;

    public CsvDashboardService(IStaffRepository staff) => _staff = staff;

    public IReadOnlyList<DashboardLine> LoadLines()
    {
        try
        {
            var articles = LoadArticles();
            var lines = new List<DashboardLine>();
            foreach (var row in CsvFile.Read(StockMovementLog.MovementFile))
            {
                var type = CsvFile.Get(row, "movement_type");
                var isReturn = type == "return";
                if (!isReturn && type != "sale")
                {
                    continue;
                }

                var articleId = CsvFile.Get(row, "article_id");
                if (!articles.TryGetValue(articleId, out var article)
                    || !DateTime.TryParseExact(CsvFile.Get(row, "created_at"), MovementDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                    || !int.TryParse(CsvFile.Get(row, "stock_quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity)
                    || !decimal.TryParse(CsvFile.Get(row, "selling_price"), NumberStyles.Number, CultureInfo.InvariantCulture, out var price))
                {
                    continue;
                }

                var cost = decimal.TryParse(CsvFile.Get(row, "cost_price"), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedCost) ? parsedCost : 0m;
                var receipt = CsvFile.Get(row, "receipt_number");
                var transaction = receipt.Length > 0 ? ISaleLedger.Normalize(receipt) : CsvFile.Get(row, "movement_id");
                lines.Add(new DashboardLine(
                    transaction, at, article.Brand, article.ProductType, _staff.NameOf(CsvFile.Get(row, "staff_id")),
                    Math.Abs(quantity), price, cost, isReturn));
            }

            return lines;
        }
        catch (IOException)
        {
            return [];
        }
    }

    public IReadOnlyList<StockOnHand> LoadStock()
    {
        try
        {
            var articles = LoadArticles();
            var onHand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in CsvFile.Read(StockMovementLog.MovementFile))
            {
                if (int.TryParse(CsvFile.Get(row, "stock_quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity))
                {
                    var articleId = CsvFile.Get(row, "article_id");
                    onHand[articleId] = onHand.GetValueOrDefault(articleId) + quantity;
                }
            }

            return [.. articles.Select(pair => new StockOnHand(pair.Key, pair.Value.Name, pair.Value.Sku, Math.Max(0, onHand.GetValueOrDefault(pair.Key))))];
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static Dictionary<string, (string Name, string Sku, string Brand, string ProductType)> LoadArticles()
    {
        var articles = new Dictionary<string, (string Name, string Sku, string Brand, string ProductType)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in CsvFile.Read(StockMovementLog.ArticleFile))
        {
            var active = CsvFile.Get(row, "is_active");
            if (active.Length > 0 && bool.TryParse(active, out var isActive) && !isActive)
            {
                continue;
            }

            articles[CsvFile.Get(row, "article_id")] = (
                CsvFile.Get(row, "article_name"),
                CsvFile.Get(row, "sku"),
                CsvFile.Get(row, "brand_name"),
                CsvFile.Get(row, "product_type"));
        }

        return articles;
    }
}
