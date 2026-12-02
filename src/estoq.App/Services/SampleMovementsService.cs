using System.Globalization;
using Estoq.Core.Movements;
using Estoq.Core.Products;

namespace Estoq.App.Services;

/// <summary>
/// Movements read from the development CSV fixtures. The movements file has no staff column yet, so a sale's staff is taken from the
/// sale with the same receipt number (the Sales sample history); other movements show no staff until the back end records who made them.
/// </summary>
public sealed class SampleMovementsService : IMovementsService
{
    private const string ColourFile = "dummy_colors.csv";
    private const string MovementDateFormat = "dd-MM-yy HH:mm";

    private readonly ISalesService _sales;

    public SampleMovementsService(ISalesService sales) => _sales = sales;

    public string BaseCurrency => _sales.BaseCurrency;

    public IReadOnlyList<MovementRecord> GetMovements()
    {
        var articles = SampleCsv.Read(StockMovementLog.ArticleFile)
            .Where(row => SampleCsv.Get(row, "article_id").Length > 0)
            .GroupBy(row => SampleCsv.Get(row, "article_id"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var hexByColour = SampleCsv.Read(ColourFile)
            .Where(row => SampleCsv.Get(row, "color_name").Length > 0)
            .GroupBy(row => SampleCsv.Get(row, "color_name"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => SampleCsv.Get(group.First(), "hex_code"), StringComparer.OrdinalIgnoreCase);

        // Receipt numbers in the movements file are the sale's number without the "S-" prefix.
        var staffByReceipt = _sales.GetSales()
            .Where(sale => sale.ReceiptNumber.Length > 2)
            .GroupBy(sale => sale.ReceiptNumber[2..], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Staff, StringComparer.OrdinalIgnoreCase);

        var result = new List<MovementRecord>();
        foreach (var row in SampleCsv.Read(StockMovementLog.MovementFile))
        {
            if (!MovementKinds.TryParse(SampleCsv.Get(row, "movement_type"), out var kind)
                || !int.TryParse(SampleCsv.Get(row, "stock_quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity)
                || !DateTime.TryParseExact(SampleCsv.Get(row, "created_at"), MovementDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            {
                continue;
            }

            var articleId = SampleCsv.Get(row, "article_id");
            articles.TryGetValue(articleId, out var article);
            var receipt = SampleCsv.Get(row, "receipt_number");
            var colour = article is null ? string.Empty : SampleCsv.Get(article, "color");
            var staff = kind == MovementKind.Sale && staffByReceipt.TryGetValue(receipt, out var name) ? name : string.Empty;

            result.Add(new MovementRecord(
                SampleCsv.Get(row, "movement_id"),
                at,
                kind,
                articleId,
                article is null ? articleId : ProductName(article),
                article is null ? string.Empty : SampleCsv.Get(article, "sku"),
                NullIfEmpty(article is null ? string.Empty : SampleCsv.Get(article, "size")),
                NullIfEmpty(colour),
                hexByColour.GetValueOrDefault(colour) ?? string.Empty,
                quantity,
                ParseMoney(SampleCsv.Get(row, "selling_price")),
                ParseMoney(SampleCsv.Get(row, "cost_price")),
                receipt,
                SampleCsv.Get(row, "movement_description"),
                staff,
                SampleCsv.Get(row, "location_code")));
        }

        return result;
    }

    public IReadOnlyList<string> GetStaffNames() => GetMovements()
        .Select(movement => movement.Staff)
        .Where(name => name.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    private static string ProductName(Dictionary<string, string> article)
    {
        var name = ProductNaming.GenerateName(
            SampleCsv.Get(article, "brand_name"),
            SampleCsv.Get(article, "product_type"),
            SampleCsv.Get(article, "model_label"));
        return name.Length > 0 ? name : SampleCsv.Get(article, "article_name");
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static decimal ParseMoney(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : 0m;
}
