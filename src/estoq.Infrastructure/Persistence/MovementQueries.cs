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
    public static IQueryable<MovementLine> Lines(EstoqDbContext context) =>
        Lines(context, context.StockMovements.AsNoTracking());

    /// <summary>The table's lines for the movements in <paramref name="movements"/> (already filtered), with the names joined on.</summary>
    private static IQueryable<MovementLine> Lines(EstoqDbContext context, IQueryable<StockMovement> movements)
    {
        ArgumentNullException.ThrowIfNull(context);
        var known = Enum.GetValues<MovementKind>().Select(MovementKinds.Code).ToList();
        return from m in movements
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

    public static IQueryable<MovementLine> Filtered(EstoqDbContext context, MovementFilter filter) =>
        Lines(context, FilteredMovements(context, filter));

    private static IQueryable<MovementLine> Ordered(IQueryable<MovementLine> lines, MovementQuery query)
    {
        var descending = query.Descending;
        switch (query.Sort)
        {
            case MovementSort.Product:
                return Then(Order(lines, r => EF.Functions.Collate(r.ProductName, "NOCASE"), descending));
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
    private static Expression<Func<StockMovement, int>> TypeRank(IReadOnlyList<MovementKind> order)
    {
        var movement = Expression.Parameter(typeof(StockMovement), "m");
        var code = Expression.Property(movement, nameof(StockMovement.MovementType));
        Expression rank = Expression.Constant(order.Count);
        for (var index = order.Count - 1; index >= 0; index--)
        {
            rank = Expression.Condition(
                Expression.Equal(code, Expression.Constant(MovementKinds.Code(order[index]))),
                Expression.Constant(index),
                rank);
        }

        return Expression.Lambda<Func<StockMovement, int>>(rank, movement);
    }

    /// <summary>
    /// One page of movements. Date order continues after <paramref name="after"/> (the cursor of the last row held); the other
    /// sorts skip <paramref name="offset"/> rows. Ties in date order are broken by the newest id first, either direction.
    /// </summary>
    public static PageResult<MovementLine> Page(EstoqDbContext context, MovementQuery query, PageCursor? after, int offset, int size)
    {
        var movements = FilteredMovements(context, query.Filter);
        var byDate = query.Sort == MovementSort.Date;
        if (byDate && after is { } cursor)
        {
            movements = query.Descending
                ? movements.Where(m => m.CreatedAt < cursor.At || (m.CreatedAt == cursor.At && m.MovementId < cursor.Id))
                : movements.Where(m => m.CreatedAt > cursor.At || (m.CreatedAt == cursor.At && m.MovementId < cursor.Id));
        }

        // Sorts by a name need the joined columns for every candidate row; the others pick the page's movements from the movements table alone.
        if (query.Sort is MovementSort.Product or MovementSort.Reference or MovementSort.Staff)
        {
            return QueryParts.Read(Ordered(Lines(context, movements), query), offset, size, r => new PageCursor(r.Movement.CreatedAt, r.Movement.MovementId));
        }

        var picked = OrderedMovements(movements, query).Skip(byDate ? 0 : offset).Take(size + 1).ToList();
        var hasMore = picked.Count > size;
        if (hasMore)
        {
            picked.RemoveAt(picked.Count - 1);
        }

        var rows = Describe(context, picked);
        return new PageResult<MovementLine>(rows, hasMore, picked.Count == 0 ? null : new PageCursor(picked[^1].CreatedAt, picked[^1].MovementId));
    }

    /// <summary>
    /// Adds the names to a page of movements with a few small lookups by primary key (variants, sales, people, locations) instead of one wide
    /// join: the planner joined the whole movements table first when the page's movements came in as a filter.
    /// </summary>
    private static List<MovementLine> Describe(EstoqDbContext context, List<StockMovement> movements)
    {
        if (movements.Count == 0)
        {
            return [];
        }

        var variantIds = movements.Select(m => m.VariantId).Distinct().ToList();
        var variants = (from v in context.ProductVariants.AsNoTracking()
                        where variantIds.Contains(v.VariantId)
                        join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
                        join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
                        join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
                        join s in context.Sizes.AsNoTracking() on v.SizeId equals s.SizeId into sizes
                        from s in sizes.DefaultIfEmpty()
                        join k in context.Colors.AsNoTracking() on v.ColorId equals k.ColorId into colours
                        from k in colours.DefaultIfEmpty()
                        select new
                        {
                            v.VariantId,
                            v.Sku,
                            p.ProductName,
                            p.ModelLabel,
                            Brand = b.BrandName,
                            Type = t.TypeName,
                            Size = s == null ? null : s.SizeName,
                            Colour = k == null ? null : k.ColorName,
                            Hex = k == null ? null : k.HexCode,
                        }).ToDictionary(row => row.VariantId);
        var saleIds = movements.Where(m => m.SaleId != null).Select(m => m.SaleId!.Value).Distinct().ToList();
        var receipts = saleIds.Count == 0
            ? []
            : context.Sales.AsNoTracking().Where(sale => saleIds.Contains(sale.SaleId)).Select(sale => new { sale.SaleId, sale.ReceiptNumber })
                .ToDictionary(sale => sale.SaleId, sale => sale.ReceiptNumber);
        var userIds = movements.Select(m => m.UserId).Distinct().ToList();
        var staff = context.Users.AsNoTracking().Where(u => userIds.Contains(u.UserId)).Select(u => new { u.UserId, u.FullName }).ToDictionary(u => u.UserId, u => u.FullName);
        var locationIds = movements.Where(m => m.LocationId != null).Select(m => m.LocationId!.Value).Distinct().ToList();
        var locations = locationIds.Count == 0
            ? []
            : context.Locations.AsNoTracking().Where(l => locationIds.Contains(l.LocationId)).Select(l => new { l.LocationId, l.LocationCode })
                .ToDictionary(l => l.LocationId, l => l.LocationCode);

        var lines = new List<MovementLine>(movements.Count);
        foreach (var m in movements)
        {
            if (!variants.TryGetValue(m.VariantId, out var v) || !staff.TryGetValue(m.UserId, out var name))
            {
                continue;
            }

            lines.Add(new MovementLine
            {
                Movement = m,
                Sku = v.Sku,
                ProductName = v.ProductName,
                ModelLabel = v.ModelLabel,
                Brand = v.Brand,
                Type = v.Type,
                Size = v.Size,
                Colour = v.Colour,
                Hex = v.Hex,
                Receipt = m.SaleId is { } saleId && receipts.TryGetValue(saleId, out var receipt) ? receipt : null,
                Staff = name,
                Location = m.LocationId is { } locationId && locations.TryGetValue(locationId, out var code) ? code : null,
            });
        }

        return lines;
    }

    private static IOrderedQueryable<StockMovement> OrderedMovements(IQueryable<StockMovement> movements, MovementQuery query)
    {
        var descending = query.Descending;
        switch (query.Sort)
        {
            case MovementSort.Type:
                var rank = TypeRank(query.KindOrder ?? Enum.GetValues<MovementKind>());
                return Then(descending ? movements.OrderByDescending(rank) : movements.OrderBy(rank));
            case MovementSort.Quantity:
                return Then(descending ? movements.OrderByDescending(m => m.ChangeQuantity) : movements.OrderBy(m => m.ChangeQuantity));
            default:
                return (descending ? movements.OrderByDescending(m => m.CreatedAt) : movements.OrderBy(m => m.CreatedAt))
                    .ThenByDescending(m => m.MovementId);
        }

        static IOrderedQueryable<StockMovement> Then(IOrderedQueryable<StockMovement> ordered) =>
            ordered.ThenByDescending(m => m.CreatedAt).ThenByDescending(m => m.MovementId);
    }

    /// <summary>
    /// The movements the filters match, read from the movements table alone. Every filter is a test on the movement's own columns: the text
    /// is first matched where it lives (catalogue, receipts, staff: a few tens of thousands of rows) into variant, sale and person ids, and the
    /// movements are then found through their indexes. The page, the figures and the count all start here and join names on only afterwards.
    /// </summary>
    private static IQueryable<StockMovement> FilteredMovements(EstoqDbContext context, MovementFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var movements = context.StockMovements.AsNoTracking();
        if (filter.Dates is { } dates)
        {
            var (from, until) = QueryParts.Bounds(dates);
            movements = movements.Where(m => m.CreatedAt >= from && m.CreatedAt < until);
        }

        if (filter.Kinds is { Count: > 0 } kinds)
        {
            var codes = kinds.Select(MovementKinds.Code).ToList();
            movements = movements.Where(m => codes.Contains(m.MovementType));
        }

        if (filter.StaffNames is { Count: > 0 } staff)
        {
            var names = staff.ToList();
            var staffIds = context.Users.AsNoTracking().Where(u => names.Contains(u.FullName)).Select(u => u.UserId).ToList();
            movements = movements.Where(m => staffIds.Contains(m.UserId));
        }

        if (filter.Text?.Trim() is { Length: > 0 } text)
        {
            var pattern = QueryParts.Contains(text);
            var variantIds = (from v in context.ProductVariants.AsNoTracking()
                              join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
                              join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
                              join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
                              join s in context.Sizes.AsNoTracking() on v.SizeId equals s.SizeId into sizes
                              from s in sizes.DefaultIfEmpty()
                              join k in context.Colors.AsNoTracking() on v.ColorId equals k.ColorId into colours
                              from k in colours.DefaultIfEmpty()
                              where EF.Functions.Like(p.ProductName, pattern, QueryParts.LikeEscape)
                                  || EF.Functions.Like(b.BrandName + " " + t.TypeName + ", " + p.ModelLabel, pattern, QueryParts.LikeEscape)
                                  || EF.Functions.Like(v.Sku, pattern, QueryParts.LikeEscape)
                                  || (v.InternalBarcode != null && EF.Functions.Like(v.InternalBarcode, pattern, QueryParts.LikeEscape))
                                  || (v.SupplierBarcode != null && EF.Functions.Like(v.SupplierBarcode, pattern, QueryParts.LikeEscape))
                                  || EF.Functions.Like(s.SizeName, pattern, QueryParts.LikeEscape)
                                  || EF.Functions.Like(k.ColorName, pattern, QueryParts.LikeEscape)
                              select v.VariantId).ToList();
            var saleIds = context.Sales.AsNoTracking()
                .Where(sale => EF.Functions.Like(sale.ReceiptNumber, pattern, QueryParts.LikeEscape))
                .Select(sale => (int?)sale.SaleId).ToList();
            var userIds = context.Users.AsNoTracking()
                .Where(u => EF.Functions.Like(u.FullName, pattern, QueryParts.LikeEscape))
                .Select(u => u.UserId).ToList();
            // A movement number is matched whole: "1042" finds movement 1042 (substring matching of numbers could only scan every movement).
            long? movementId = long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;
            movements = movements.Where(m =>
                variantIds.Contains(m.VariantId)
                || saleIds.Contains(m.SaleId)
                || userIds.Contains(m.UserId)
                || m.MovementId == movementId
                || EF.Functions.Like(m.MovementDescription, pattern, QueryParts.LikeEscape));
        }

        return movements;
    }

    public static int Count(EstoqDbContext context, MovementFilter filter) =>
        FilteredMovements(context, filter).Count();

    /// <summary>The KPI figures over everything the filters match: aggregates in SQL, never a sum over loaded rows.</summary>
    public static MovementSummary Summary(EstoqDbContext context, MovementFilter filter)
    {
        var totals = FilteredMovements(context, filter)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(),
                In = g.Sum(m => m.ChangeQuantity > 0 ? m.ChangeQuantity : 0),
                Out = g.Sum(m => m.ChangeQuantity < 0 ? -m.ChangeQuantity : 0),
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
