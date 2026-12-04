using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Core.Stock;
using Estoq.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

public sealed class DbStockAdjustmentService(
    IAppDatabase database, INotificationService notifications, ISessionService session, IStoreSettingsTable store,
    ActionGuard guard, IActorProvider actors) : IStockAdjustmentService
{
    public StockItem? FindByCode(string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        using var context = database.Open();
        var row = CatalogQueries.Variants(context).FirstOrDefault(r => r.Variant.IsActive
            && (r.Variant.SupplierBarcode == trimmed || r.Variant.InternalBarcode == trimmed || r.Variant.Sku == trimmed));
        return row is null ? null : ToItem(row);
    }

    public StockItem? Find(string articleId)
    {
        var id = CatalogQueries.Id(articleId);
        using var context = database.Open();
        var row = CatalogQueries.Variants(context).FirstOrDefault(r => r.Variant.IsActive && r.Variant.VariantId == id);
        return row is null ? null : ToItem(row);
    }

    public IReadOnlyList<StockItem> Search(string text, int maxResults)
    {
        var query = text.Trim();
        if (query.Length == 0)
        {
            return [];
        }

        using var context = database.Open();
        var rows = CatalogQueries.Variants(context)
            .Where(r => r.Variant.IsActive
                && (EF.Functions.Like(r.Product.ProductName, "%" + query + "%")
                    || EF.Functions.Like(r.Variant.Sku, "%" + query + "%")
                    || (r.Variant.SupplierBarcode != null && EF.Functions.Like(r.Variant.SupplierBarcode, "%" + query + "%"))
                    || (r.Variant.InternalBarcode != null && EF.Functions.Like(r.Variant.InternalBarcode, "%" + query + "%"))))
            .Take(200)
            .ToList();
        return [.. rows.Select(ToItem)
            .OrderByDescending(item => item.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)
                || item.Barcode.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                || item.Sku.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Take(maxResults)];
    }

    public AdjustmentReceipt Apply(AdjustmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        guard.Require(actors.Current, Permission.AdjustStock);
        using var context = database.Open();

        var lines = new List<(StockItem Item, int Counted, int Difference)>();
        foreach (var requested in request.Items)
        {
            var id = CatalogQueries.Id(requested.ArticleId);
            var row = CatalogQueries.Variants(context).FirstOrDefault(r => r.Variant.VariantId == id);
            if (row is null)
            {
                continue;
            }

            var item = ToItem(row);
            var counted = StockAdjustmentRules.ClampCounted(request.Type, item.OnHand, requested.Counted);
            var difference = counted - item.OnHand;
            if (difference != 0)
            {
                lines.Add((item, counted, difference));
            }
        }

        if (lines.Count == 0)
        {
            return new AdjustmentReceipt([]);
        }

        // One transaction for the whole adjustment, so it is never half applied.
        var description = StockMovementText.Describe(request.Reference, request.Notes);
        var adjustmentId = AdjustmentWriter.Record(
            context,
            request.Type,
            request.Reason,
            description.Length > 0 ? description : null,
            session.CurrentUser?.StaffId ?? 0,
            DateTime.Now,
            CatalogQueries.DefaultLocationId(context, store),
            [.. lines.Select(line => new AdjustmentEntry(CatalogQueries.Id(line.Item.ArticleId), line.Difference))],
            description.Length > 0 ? description : null);

        var movementIds = context.StockMovements.AsNoTracking()
            .Where(m => m.AdjustmentId == adjustmentId)
            .ToDictionary(m => m.VariantId, m => m.MovementId);
        var applied = lines.Select(line => new AppliedAdjustmentItem(
            line.Item,
            line.Item.OnHand,
            line.Difference,
            line.Counted,
            CatalogQueries.Text((int)movementIds.GetValueOrDefault(CatalogQueries.Id(line.Item.ArticleId))))).ToList();

        // Applying clears the "needs stock correction" notification of the corrected items.
        foreach (var line in applied)
        {
            ClearSoldWithoutStock(line.Item.ArticleId);
        }

        return new AdjustmentReceipt(applied);
    }

    private void ClearSoldWithoutStock(string articleId)
    {
        foreach (var notification in notifications.GetAll()
                     .Where(n => n.Kind == NotificationKind.SoldWithoutStock
                         && n.Target is { Kind: NotificationTargetKind.Article } target
                         && target.Id == articleId))
        {
            notifications.MarkRead(notification.NotificationId);
            notifications.Clear(notification.NotificationId);
        }
    }

    private static StockItem ToItem(VariantRow row) => new(
        row.ArticleId,
        row.Product.ProductName,
        row.Size,
        row.Colour,
        row.Variant.Sku,
        row.Barcode,
        row.Variant.OnHandQuantity);
}

/// <summary>Text for a movement's description column.</summary>
internal static class StockMovementText
{
    public static string Describe(string first, string note)
    {
        var head = first.ReplaceLineEndings(" ").Trim();
        var tail = note.ReplaceLineEndings(" ").Trim();
        return head.Length > 0 && tail.Length > 0 ? $"{head} - {tail}" : head.Length > 0 ? head : tail;
    }
}
