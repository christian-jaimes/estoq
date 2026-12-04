using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Persistence;

/// <summary>Where the next page starts: the last row the caller already has. Newest first, ties broken by id.</summary>
public readonly record struct PageCursor(DateTime At, long Id);

/// <summary>
/// Keyset paging for the long histories. Cost stays flat however deep the user scrolls (unlike OFFSET), and it uses
/// <c>ix_sales_sold_at</c> / <c>ix_stock_movements_created_at</c>.
/// </summary>
public static class KeysetPage
{
    public static List<Sale> Sales(EstoqDbContext context, PageCursor? after, int size, int? userId = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        IQueryable<Sale> query = context.Sales.AsNoTracking();
        if (userId is not null)
        {
            query = query.Where(s => s.UserId == userId);
        }

        if (after is { } cursor)
        {
            query = query.Where(s => s.SoldAt < cursor.At || (s.SoldAt == cursor.At && s.SaleId < cursor.Id));
        }

        return query.OrderByDescending(s => s.SoldAt).ThenByDescending(s => s.SaleId).Take(size).ToList();
    }

    public static List<StockMovement> Movements(EstoqDbContext context, PageCursor? after, int size, int? variantId = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        IQueryable<StockMovement> query = context.StockMovements.AsNoTracking();
        if (variantId is not null)
        {
            query = query.Where(m => m.VariantId == variantId);
        }

        if (after is { } cursor)
        {
            query = query.Where(m => m.CreatedAt < cursor.At || (m.CreatedAt == cursor.At && m.MovementId < cursor.Id));
        }

        return query.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.MovementId).Take(size).ToList();
    }
}
