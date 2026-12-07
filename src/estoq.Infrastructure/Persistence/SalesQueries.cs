using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using CorePaymentMethod = Estoq.Core.Sales.PaymentMethod;

namespace Estoq.Infrastructure.Persistence;

/// <summary>What the Sales page asks the database for. <paramref name="OnlyUserId"/> limits it to one person's sales (a cashier sees only their own).</summary>
public sealed record SalesQuery(SalesFilter Filter, SalesSort Sort = SalesSort.Date, bool Descending = true, int? OnlyUserId = null);

/// <summary>
/// The Sales page's reads, all done by SQL: filters, search, sort, paging and the KPI figures. Date order pages by keyset
/// (<c>ix_sales_sold_at</c>, flat cost however deep the scroll); the other sorts page by offset over a total order.
/// </summary>
public static class SalesQueries
{
    private const string Completed = "Completed";

    public static IQueryable<Sale> Filtered(EstoqDbContext context, SalesQuery query)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(query);
        var filter = query.Filter;
        IQueryable<Sale> sales = context.Sales.AsNoTracking();

        if (query.OnlyUserId is { } userId)
        {
            sales = sales.Where(s => s.UserId == userId);
        }

        if (filter.Dates is { } dates)
        {
            var (from, until) = QueryParts.Bounds(dates);
            sales = sales.Where(s => s.SoldAt >= from && s.SoldAt < until);
        }

        if (filter.Methods is { Count: > 0 } methods)
        {
            var methodIds = MethodIds(context, methods);
            sales = sales.Where(s => s.Payments.Any(p => methodIds.Contains(p.PaymentMethodId)));
        }

        if (filter.StaffNames is { Count: > 0 } staff)
        {
            var names = staff.ToList();
            sales = sales.Where(s => context.Users.Any(u => u.UserId == s.UserId && names.Contains(u.FullName)));
        }

        if (filter.Text?.Trim() is { Length: > 0 } text)
        {
            var pattern = QueryParts.Contains(text);
            // The text is matched where it lives (catalogue, staff: a few tens of thousands of rows) into id lists; the sales are then found through
            // their own index and the items' variant index, not by testing five correlated lookups on every sale.
            var variantIds = (from v in context.ProductVariants.AsNoTracking()
                              join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
                              where EF.Functions.Like(v.Sku, pattern, QueryParts.LikeEscape) || EF.Functions.Like(p.ProductName, pattern, QueryParts.LikeEscape)
                                  || (v.InternalBarcode != null && EF.Functions.Like(v.InternalBarcode, pattern, QueryParts.LikeEscape))
                                  || (v.SupplierBarcode != null && EF.Functions.Like(v.SupplierBarcode, pattern, QueryParts.LikeEscape))
                              select v.VariantId).ToList();
            var userIds = context.Users.AsNoTracking()
                .Where(u => EF.Functions.Like(u.FullName, pattern, QueryParts.LikeEscape))
                .Select(u => u.UserId).ToList();
            sales = sales.Where(s =>
                EF.Functions.Like("S-" + s.ReceiptNumber, pattern, QueryParts.LikeEscape)
                || userIds.Contains(s.UserId)
                || context.SaleItems.Any(i => i.SaleId == s.SaleId && variantIds.Contains(i.VariantId)));
        }

        return sales;
    }

    /// <summary>The payment method rows a ticked set of methods stands for (a code this version does not know counts as Other, like the page shows it).</summary>
    private static List<int> MethodIds(EstoqDbContext context, IReadOnlyCollection<CorePaymentMethod> methods) =>
        [.. context.PaymentMethods.AsNoTracking()
            .AsEnumerable()
            .Where(m => methods.Contains(Enum.TryParse<CorePaymentMethod>(m.MethodCode, true, out var method) ? method : CorePaymentMethod.Other))
            .Select(m => m.PaymentMethodId)];

    private static IQueryable<Sale> Ordered(EstoqDbContext context, IQueryable<Sale> sales, SalesSort sort, bool descending)
    {
        // Every order ends on the newest sale first, then the id, so the order is total and a page boundary never splits a tie.
        switch (sort)
        {
            case SalesSort.Receipt:
                return Then(Order(sales, s => s.ReceiptNumber, descending));
            case SalesSort.Staff:
                return Then(Order(sales, s => EF.Functions.Collate(context.Users.Where(u => u.UserId == s.UserId).Select(u => u.FullName).FirstOrDefault()!, "NOCASE"), descending));
            case SalesSort.Total:
                return Then(Order(sales, s => s.TotalAmount, descending));
            case SalesSort.Items:
                return Then(Order(sales, s => s.Items.Sum(i => i.Quantity), descending));
            case SalesSort.Tax:
                return Then(Order(sales, s => s.TaxAmount, descending));
            case SalesSort.Status:
                return Then(Order(sales, s => s.Status == "Completed" ? 0 : s.Status == "Returned" ? 1 : 2, descending));
            default:
                return (descending ? sales.OrderByDescending(s => s.SoldAt) : sales.OrderBy(s => s.SoldAt)).ThenByDescending(s => s.SaleId);
        }

        static IOrderedQueryable<Sale> Then(IOrderedQueryable<Sale> ordered) => ordered.ThenByDescending(s => s.SoldAt).ThenByDescending(s => s.SaleId);

        static IOrderedQueryable<Sale> Order<TKey>(IQueryable<Sale> source, System.Linq.Expressions.Expression<Func<Sale, TKey>> key, bool desc) =>
            desc ? source.OrderByDescending(key) : source.OrderBy(key);
    }

    /// <summary>
    /// One page of sales with their lines and payments. Date order continues after <paramref name="after"/> (the cursor of the last row held);
    /// the other sorts skip <paramref name="offset"/> rows.
    /// </summary>
    public static PageResult<Sale> Page(EstoqDbContext context, SalesQuery query, PageCursor? after, int offset, int size)
    {
        var sales = Filtered(context, query);
        var byDate = query.Sort == SalesSort.Date;
        if (byDate && after is { } cursor)
        {
            sales = query.Descending
                ? sales.Where(s => s.SoldAt < cursor.At || (s.SoldAt == cursor.At && s.SaleId < cursor.Id))
                : sales.Where(s => s.SoldAt > cursor.At || (s.SoldAt == cursor.At && s.SaleId < cursor.Id));
        }

        var ordered = Ordered(context, sales, query.Sort, query.Descending)
            .Include(s => s.Items)
            .Include(s => s.Payments);
        return QueryParts.Read(ordered, byDate ? 0 : offset, size, s => new PageCursor(s.SoldAt, s.SaleId));
    }

    /// <summary>The newest sales whose receipt number contains the text (the top bar search), with how many match in all.</summary>
    public static (List<Sale> Rows, int Total) FindReceipts(EstoqDbContext context, int? onlyUserId, string text, int limit)
    {
        var pattern = QueryParts.Contains(text);
        IQueryable<Sale> sales = context.Sales.AsNoTracking().Where(s => EF.Functions.Like("S-" + s.ReceiptNumber, pattern, QueryParts.LikeEscape));
        if (onlyUserId is { } userId)
        {
            sales = sales.Where(s => s.UserId == userId);
        }

        var total = sales.Count();
        var rows = sales.OrderByDescending(s => s.SoldAt).ThenByDescending(s => s.SaleId).Take(limit).Include(s => s.Items).Include(s => s.Payments).ToList();
        return (rows, total);
    }

    /// <summary>How many sales the filters match.</summary>
    public static int Count(EstoqDbContext context, SalesQuery query) => Filtered(context, query).Count();

    /// <summary>The KPI figures over everything the filters match: aggregates in SQL, never a sum over loaded rows. Voided and returned sales are not revenue.</summary>
    public static SalesSummary Summary(EstoqDbContext context, SalesQuery query)
    {
        var completed = Filtered(context, query).Where(s => s.Status == Completed);
        var totals = completed
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Total = g.Sum(s => s.TotalAmount), Tax = g.Sum(s => s.TaxAmount) })
            .FirstOrDefault();
        if (totals is null)
        {
            return default;
        }

        var ids = completed.Select(s => s.SaleId);
        var lines = context.SaleItems.AsNoTracking()
            .Where(i => ids.Contains(i.SaleId))
            .GroupBy(_ => 1)
            .Select(g => new { Units = g.Sum(i => (long)i.Quantity), Cost = g.Sum(i => i.UnitCost * i.Quantity) })
            .FirstOrDefault();

        return SalesSummary.From(
            Scaled.ToDecimal(totals.Total),
            totals.Count,
            (int)(lines?.Units ?? 0),
            Scaled.ToDecimal(totals.Tax),
            Scaled.ToDecimal(lines?.Cost ?? 0));
    }

    /// <summary>Every sale the filters match in the table's order, read in batches so a long history never sits in memory at once (the CSV export).</summary>
    public static IEnumerable<Sale> Batches(EstoqDbContext context, SalesQuery query, int batchSize)
    {
        PageCursor? after = null;
        var offset = 0;
        while (true)
        {
            var page = Page(context, query, after, offset, batchSize);
            foreach (var sale in page.Rows)
            {
                yield return sale;
            }

            if (!page.HasMore)
            {
                yield break;
            }

            after = page.Next;
            offset += page.Rows.Count;
        }
    }

    /// <summary>The people who have made sales (within <paramref name="onlyUserId"/> when given), for the staff filter.</summary>
    public static List<string> StaffNames(EstoqDbContext context, int? onlyUserId) =>
        [.. context.Users.AsNoTracking()
            .Where(u => context.Sales.Any(s => s.UserId == u.UserId) && (onlyUserId == null || u.UserId == onlyUserId))
            .Select(u => u.FullName)
            .AsEnumerable()
            .Order(StringComparer.CurrentCultureIgnoreCase)];
}
