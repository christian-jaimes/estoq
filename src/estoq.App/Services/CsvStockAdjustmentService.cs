using System.Globalization;
using Estoq.Core.Stock;

namespace Estoq.App.Services;

/// <summary>
/// Stock adjustments on the dummy data files: an adjustment appends one row per item to <c>dummy_stock_movements.csv</c>,
/// and stock on hand is the sum of an article's movements (<c>dummy_article.csv</c> is the article dimension).
/// The reference and notes are kept in the movement description and the person in staff_id; the reason is kept by the back end's audit log.
/// </summary>
public sealed class CsvStockAdjustmentService : IStockAdjustmentService
{
    private const string ArticleFile = "dummy_article.csv";
    private const string MovementFile = "dummy_stock_movements.csv";

    private readonly INotificationService _notifications;
    private readonly ISessionService _session;
    private readonly IStoreSettingsTable _store;

    public CsvStockAdjustmentService(INotificationService notifications, ISessionService session, IStoreSettingsTable store)
    {
        _notifications = notifications;
        _session = session;
        _store = store;
    }

    public StockItem? FindByCode(string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        return Load().FirstOrDefault(item =>
            string.Equals(item.Barcode, trimmed, StringComparison.Ordinal)
            || string.Equals(item.Sku, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public StockItem? Find(string articleId) =>
        Load().FirstOrDefault(item => string.Equals(item.ArticleId, articleId, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<StockItem> Search(string text, int maxResults)
    {
        var query = text.Trim();
        if (query.Length == 0)
        {
            return [];
        }

        return Load()
            .Where(item => item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || item.Barcode.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Sku.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)
                || item.Barcode.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                || item.Sku.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Take(maxResults)
            .ToList();
    }

    public AdjustmentReceipt Apply(AdjustmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var articles = CsvFile.Read(ArticleFile).ToDictionary(row => CsvFile.Get(row, "article_id"), StringComparer.OrdinalIgnoreCase);
        var items = Load().ToDictionary(item => item.ArticleId, StringComparer.OrdinalIgnoreCase);
        var movementRows = CsvFile.Read(MovementFile);
        var nextMovement = movementRows
            .Select(row => CsvFile.Get(row, "movement_id"))
            .Where(id => id.StartsWith("MOV-", StringComparison.OrdinalIgnoreCase))
            .Select(id => int.TryParse(id.AsSpan(4), out var number) ? number : 0)
            .DefaultIfEmpty(0).Max() + 1;
        var now = DateTime.Now.ToString("dd-MM-yy HH:mm", CultureInfo.InvariantCulture);
        var movementType = StockAdjustmentRules.MovementType(request.Type);

        var description = CsvFile.Escape(StockMovementLog.Describe(request.Reference, request.Notes));
        var applied = new List<AppliedAdjustmentItem>();
        var lines = new List<string>();
        foreach (var requested in request.Items)
        {
            if (!items.TryGetValue(requested.ArticleId, out var item))
            {
                continue;
            }

            var counted = StockAdjustmentRules.ClampCounted(request.Type, item.OnHand, requested.Counted);
            var difference = counted - item.OnHand;
            if (difference == 0)
            {
                continue;
            }

            var article = articles[item.ArticleId];
            var movementId = $"MOV-{nextMovement++}";
            lines.Add(string.Join(',',
                movementId,
                item.ArticleId,
                movementType,
                CsvFile.Get(article, "standard_cost_price"),
                CsvFile.Get(article, "retail_selling_price"),
                difference.ToString(CultureInfo.InvariantCulture),
                now,
                _store.DefaultLocation(),
                string.Empty,
                description,
                StockMovementLog.StaffText(_session.CurrentUser?.StaffId ?? Guid.Empty)));
            applied.Add(new AppliedAdjustmentItem(item, item.OnHand, difference, counted, movementId));
        }

        // All items are written together, so an adjustment is never half applied.
        CsvFile.Append(MovementFile, lines);

        // Applying clears the "needs stock correction" notification of the corrected items.
        foreach (var line in applied)
        {
            ClearSoldWithoutStock(line.Item.ArticleId);
        }

        return new AdjustmentReceipt(applied);
    }

    private void ClearSoldWithoutStock(string articleId)
    {
        foreach (var notification in _notifications.GetAll()
                     .Where(n => n.Kind == NotificationKind.SoldWithoutStock
                         && n.NotificationId.EndsWith("-" + articleId, StringComparison.OrdinalIgnoreCase)))
        {
            _notifications.MarkRead(notification.NotificationId);
            _notifications.Clear(notification.NotificationId);
        }
    }

    /// <summary>Every active article with its stock on hand: the sum of its movements across locations.</summary>
    private static List<StockItem> Load()
    {
        var onHand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var movement in CsvFile.Read(MovementFile))
        {
            var id = CsvFile.Get(movement, "article_id");
            if (id.Length > 0 && int.TryParse(CsvFile.Get(movement, "stock_quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity))
            {
                onHand[id] = onHand.GetValueOrDefault(id) + quantity;
            }
        }

        var items = new List<StockItem>();
        foreach (var article in CsvFile.Read(ArticleFile))
        {
            if (bool.TryParse(CsvFile.Get(article, "is_active"), out var isActive) && !isActive)
            {
                continue;
            }

            var id = CsvFile.Get(article, "article_id");
            var name = CsvFile.Get(article, "article_name");
            if (id.Length == 0 || name.Length == 0)
            {
                continue;
            }

            var size = CsvFile.Get(article, "size");
            var colour = CsvFile.Get(article, "color");
            items.Add(new StockItem(
                id,
                name,
                size.Length == 0 ? null : size,
                colour.Length == 0 ? null : colour,
                CsvFile.Get(article, "sku"),
                CsvFile.Get(article, "supplier_barcode"),
                onHand.GetValueOrDefault(id)));
        }

        return items;
    }
}
