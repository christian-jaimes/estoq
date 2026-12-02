using System.Globalization;
using Estoq.Core.Movements;
using Estoq.Core.Products;

namespace Estoq.App.Services;

/// <summary>
/// Movements read from the dummy data files: <c>dummy_stock_movements.csv</c> (facts) and <c>dummy_article.csv</c> (dimension), fresh on each call. The person on
/// each movement is named from the staff table through the movement's staff_id.
/// </summary>
public sealed class CsvMovementsService : IMovementsService
{
    private const string ColourFile = "dummy_colors.csv";
    private const string MovementDateFormat = "dd-MM-yy HH:mm";

    private readonly ISettingsService _settings;
    private readonly IStaffRepository _staff;

    public CsvMovementsService(ISettingsService settings, IStaffRepository staff)
    {
        _settings = settings;
        _staff = staff;
    }

    public string BaseCurrency => _settings.GetStore().BaseCurrency;

    public IReadOnlyList<MovementRecord> GetMovements()
    {
        var articles = CsvFile.Read(StockMovementLog.ArticleFile)
            .Where(row => CsvFile.Get(row, "article_id").Length > 0)
            .GroupBy(row => CsvFile.Get(row, "article_id"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var hexByColour = CsvFile.Read(ColourFile)
            .Where(row => CsvFile.Get(row, "color_name").Length > 0)
            .GroupBy(row => CsvFile.Get(row, "color_name"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => CsvFile.Get(group.First(), "hex_code"), StringComparer.OrdinalIgnoreCase);

        var result = new List<MovementRecord>();
        foreach (var row in CsvFile.Read(StockMovementLog.MovementFile))
        {
            if (!MovementKinds.TryParse(CsvFile.Get(row, "movement_type"), out var kind)
                || !int.TryParse(CsvFile.Get(row, "stock_quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity)
                || !DateTime.TryParseExact(CsvFile.Get(row, "created_at"), MovementDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            {
                continue;
            }

            var articleId = CsvFile.Get(row, "article_id");
            articles.TryGetValue(articleId, out var article);
            var receipt = CsvFile.Get(row, "receipt_number");
            var colour = article is null ? string.Empty : CsvFile.Get(article, "color");
            var staff = _staff.NameOf(CsvFile.Get(row, "staff_id"));

            result.Add(new MovementRecord(
                CsvFile.Get(row, "movement_id"),
                at,
                kind,
                articleId,
                article is null ? articleId : ProductName(article),
                article is null ? string.Empty : CsvFile.Get(article, "sku"),
                NullIfEmpty(article is null ? string.Empty : CsvFile.Get(article, "size")),
                NullIfEmpty(colour),
                hexByColour.GetValueOrDefault(colour) ?? string.Empty,
                quantity,
                ParseMoney(CsvFile.Get(row, "selling_price")),
                ParseMoney(CsvFile.Get(row, "cost_price")),
                receipt,
                CsvFile.Get(row, "movement_description"),
                staff,
                CsvFile.Get(row, "location_code")));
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
            CsvFile.Get(article, "brand_name"),
            CsvFile.Get(article, "product_type"),
            CsvFile.Get(article, "model_label"));
        return name.Length > 0 ? name : CsvFile.Get(article, "article_name");
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static decimal ParseMoney(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : 0m;
}
