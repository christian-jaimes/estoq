#pragma warning restore CA1305
using System.Linq.Expressions;
using Estoq.Core.Movements;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Persistence;

/// <summary>A stock movement with the names the Movements table shows next to it.</summary>
public sealed class MovementLine
{
    public required StockMovement Movement { get; init; }

    public required string Sku { get; init; }

    public required string ProductName { get; init; }

    public string? ModelLabel { get; init; }

    public required string Brand { get; init; }

    public required string Type { get; init; }

    public string? Size { get; init; }

    public string? Colour { get; init; }

    public string? Hex { get; init; }

    public string? Receipt { get; init; }

    public required string Staff { get; init; }

    public string? Location { get; init; }
}

/// <summary>What the Movements page asks the database for. <paramref name="KindOrder"/> lists the type codes in the order the sorted words read (for the Type sort).</summary>
public sealed record MovementQuery(
    MovementFilter Filter,
    MovementSort Sort = MovementSort.Date,
    bool Descending = true,
    IReadOnlyList<MovementKind>? KindOrder = null);

/// <summary>
/// The Movements page's reads, all done by SQL: filters, search, sort, paging and the KPI figures. Date order pages by keyset
/// (<c>ix_stock_movements_created_at</c>); the other sorts page by offset over a total order. A movement of a type this version
/// does not know is never listed.
/// </summary>
public static class MovementQueries
{
    public static IQueryable<MovementLine> Lines(EstoqDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var known = Enum.GetValues<MovementKind>().Select(MovementKinds.Code).ToList();
        return from m in context.StockMovements.AsNoTracking()
               where known.Contains(m.MovementType)
               join v in context.ProductVariants.AsNoTracking() on m.VariantId equals v.VariantId
               join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
               join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
               join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
               join s in context.Sizes.AsNoTracking() on v.SizeId equals s.SizeId into sizes
               from s in sizes.DefaultIfEmpty()
               join k in context.Colors.AsNoTracking() on v.ColorId equals k.ColorId into colours
               from k in colours.DefaultIfEmpty()
               join sale in context.Sales.AsNoTracking() on m.SaleId equals sale.SaleId into sales
               from sale in sales.DefaultIfEmpty()
               join u in context.Users.AsNoTracking() on m.UserId equals u.UserId
               join l in context.Locations.AsNoTracking() on m.LocationId equals l.LocationId into locations
               from l in locations.DefaultIfEmpty()
               select new MovementLine
               {
                   Movement = m,
                   Sku = v.Sku,
                   ProductName = p.ProductName,
                   ModelLabel = p.ModelLabel,
                   Brand = b.BrandName,
                   Type = t.TypeName,
                   Size = s == null ? null : s.SizeName,
                   Colour = k == null ? null : k.ColorName,
                   Hex = k == null ? null : k.HexCode,
                   Receipt = sale == null ? null : sale.ReceiptNumber,
                   Staff = u.FullName,
                   Location = l == null ? null : l.LocationCode,
               };
    }

    public static IQueryable<MovementLine> Filtered(EstoqDbContext context, MovementFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var lines = Lines(context);

        if (filter.Dates is { } dates)
        {
            var (from, until) = QueryParts.Bounds(dates);
            lines = lines.Where(r => r.Movement.CreatedAt >= from && r.Movement.CreatedAt < until);
        }

        if (filter.Kinds is { Count: > 0 } kinds)
        {
            var codes = kinds.Select(MovementKinds.Code).ToList();
            lines = lines.Where(r => codes.Contains(r.Movement.MovementType));
        }

        if (filter.StaffNames is { Count: > 0 } staff)
        {
            var names = staff.ToList();
            lines = lines.Where(r => names.Contains(r.Staff));
        }

        if (filter.Text?.Trim() is { Length: > 0 } text)
        {
            var pattern = QueryParts.Contains(text);
#pragma warning disable CA1305 // The expression becomes CAST(id AS TEXT) in SQL; no culture is involved.
            lines = lines.Where(r =>
                EF.Functions.Like(r.Movement.MovementId.ToString(), pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.ProductName, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Brand + " " + r.Type + ", " + r.ModelLabel, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Sku, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Size, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Colour, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Receipt, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Movement.MovementDescription, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Staff, pattern, QueryParts.LikeEscape));
        }

        return lines;
    }

    private static IQueryable<MovementLine> Ordered(IQueryable<MovementLine> lines, MovementQuery query)
    {
        var descending = query.Descending;
        switch (query.Sort)
        {
            case MovementSort.Type:
                return Then(Order(lines, TypeRank(query.KindOrder ?? Enum.GetValues<MovementKind>()), descending));
            case MovementSort.Product:
                return Then(Order(lines, r => EF.Functions.Collate(r.ProductName, "NOCASE"), descending));
            case MovementSort.Quantity:
                return Then(Order(lines, r => r.Movement.ChangeQuantity, descending));
            case MovementSort.Reference:
                return Then(Order(lines, r => r.Receipt ?? string.Empty, descending));
            case MovementSort.Staff:
                return Then(Order(lines, r => EF.Functions.Collate(r.Staff, "NOCASE"), descending));
            default:
                return (descending ? lines.OrderByDescending(r => r.Movement.CreatedAt) : lines.OrderBy(r => r.Movement.CreatedAt))
                    .ThenByDescending(r => r.Movement.MovementId);
        }

        static IOrderedQueryable<MovementLine> Then(IOrderedQueryable<MovementLine> ordered) =>
            ordered.ThenByDescending(r => r.Movement.CreatedAt).ThenByDescending(r => r.Movement.MovementId);

        static IOrderedQueryable<MovementLine> Order<TKey>(IQueryable<MovementLine> source, Expression<Func<MovementLine, TKey>> key, bool desc) =>
            desc ? source.OrderByDescending(key) : source.OrderBy(key);
    }

    /// <summary>The position of a movement's type in the order the words read, as a SQL CASE over the type code.</summary>
    private static Expression<Func<MovementLine, int>> TypeRank(IReadOnlyList<MovementKind> order)
    {
        var line = Expression.Parameter(typeof(MovementLine), "r");
        var code = Expression.Property(Expression.Property(line, nameof(MovementLine.Movement)), nameof(StockMovement.MovementType));
        Expression rank = Expression.Constant(order.Count);
        for (var index = order.Count - 1; index >= 0; index--)
        {
            rank = Expression.Condition(
                Expression.Equal(code, Expression.Constant(MovementKinds.Code(order[index]))),
                Expression.Constant(index),
                rank);
        }

        return Expression.Lambda<Func<MovementLine, int>>(rank, line);
    }

    /// <summary>
    /// One page of movements. Date order continues after <paramref name="after"/> (the cursor of the last row held); the other
    /// sorts skip <paramref name="offset"/> rows. Ties in date order are broken by the newest id first, either direction.
    /// </summary>
    public static PageResult<MovementLine> Page(EstoqDbContext context, MovementQuery query, PageCursor? after, int offset, int size)
    {
        var lines = Filtered(context, query.Filter);
        var byDate = query.Sort == MovementSort.Date;
        if (byDate && after is { } cursor)
        {
            lines = query.Descending
                ? lines.Where(r => r.Movement.CreatedAt < cursor.At || (r.Movement.CreatedAt == cursor.At && r.Movement.MovementId < cursor.Id))
                : lines.Where(r => r.Movement.CreatedAt > cursor.At || (r.Movement.CreatedAt == cursor.At && r.Movement.MovementId < cursor.Id));
        }

        return QueryParts.Read(Ordered(lines, query), byDate ? 0 : offset, size, r => new PageCursor(r.Movement.CreatedAt, r.Movement.MovementId));
    }

    public static int Count(EstoqDbContext context, MovementFilter filter) => Filtered(context, filter).Count();

    /// <summary>The KPI figures over everything the filters match: aggregates in SQL, never a sum over loaded rows.</summary>
    public static MovementSummary Summary(EstoqDbContext context, MovementFilter filter)
    {
        var totals = Filtered(context, filter)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(),
                In = g.Sum(r => r.Movement.ChangeQuantity > 0 ? r.Movement.ChangeQuantity : 0),
                Out = g.Sum(r => r.Movement.ChangeQuantity < 0 ? -r.Movement.ChangeQuantity : 0),
            })
            .FirstOrDefault();
        return totals is null ? default : new MovementSummary(totals.Count, totals.In, totals.Out, totals.In - totals.Out);
    }

    /// <summary>
    /// How many movements come before this one in date order (newest first) among those the filters match, or null when it is not listed.
    /// A jump from a notification uses it to load just enough rows to reveal the movement.
    /// </summary>
    public static int? PositionOf(EstoqDbContext context, MovementFilter filter, long movementId)
    {
        var lines = Filtered(context, filter);
        var target = lines.Where(r => r.Movement.MovementId == movementId).Select(r => r.Movement.CreatedAt).Cast<DateTime?>().FirstOrDefault();
        if (target is not { } at)
        {
            return null;
        }

        return lines.Count(r => r.Movement.CreatedAt > at || (r.Movement.CreatedAt == at && r.Movement.MovementId > movementId));
    }

    /// <summary>Every movement the filters match in the table's order, read in batches so a long history never sits in memory at once (the CSV export).</summary>
    public static IEnumerable<MovementLine> Batches(EstoqDbContext context, MovementQuery query, int batchSize)
    {
        PageCursor? after = null;
        var offset = 0;
        while (true)
        {
            var page = Page(context, query, after, offset, batchSize);
            foreach (var line in page.Rows)
            {
                yield return line;
            }

            if (!page.HasMore)
            {
                yield break;
            }

            after = page.Next;
            offset += page.Rows.Count;
        }
    }

    /// <summary>The people named on at least one movement, for the staff filter.</summary>
    public static List<string> StaffNames(EstoqDbContext context) =>
        [.. context.Users.AsNoTracking()
            .Where(u => context.StockMovements.Any(m => m.UserId == u.UserId))
            .Select(u => u.FullName)
            .AsEnumerable()
            .Order(StringComparer.CurrentCultureIgnoreCase)];
}
