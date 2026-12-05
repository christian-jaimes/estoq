using Estoq.Core.Movements;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.Infrastructure.Sales;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CorePaymentMethod = Estoq.Core.Sales.PaymentMethod;

namespace Estoq.Infrastructure.Tests;

/// <summary>The Sales and Movements reads run in SQL: filters, search, sort, paging and the KPI aggregates (docs/technical/data-layer.md, "Paging").</summary>
public sealed class PagedQueryTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly Fixture _f;
    private readonly int _casey;
    private readonly List<int> _saleIds = [];

    public PagedQueryTests()
    {
        _f = _db.Seed();
        using var context = _db.Context();
        var casey = new User { FullName = "Casey Cashier", Email = "casey@test.example", UserCode = "654321", Role = "Cashier", CreatedAt = _f.Now, UpdatedAt = _f.Now };
        context.Users.Add(casey);
        context.SaveChanges();
        _casey = casey.UserId;

        // Owner: 1 unit on day 0 (cash, 25.00), 3 units on day 2 (card, 75.00, later voided). Casey: 2 units on day 1 (card, 50.00), 1 unit on day 1 hour 2 (cash, 25.00).
        _saleIds.Add(Add(context, _f.UserId, 1, _f.Now, method: 1).SaleId);
        _saleIds.Add(Add(context, _casey, 2, _f.Now.AddDays(1), method: 2).SaleId);
        _saleIds.Add(Add(context, _casey, 1, _f.Now.AddDays(1).AddHours(2), method: 1).SaleId);
        var voided = Add(context, _f.UserId, 3, _f.Now.AddDays(2), method: 2);
        _saleIds.Add(voided.SaleId);
        context.Sales.Single(s => s.SaleId == voided.SaleId).Status = "Voided";
        context.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private SaleReceipt Add(EstoqDbContext context, int user, int quantity, DateTime at, int method)
    {
        var total = Scaled.From(25m) * quantity;
        return SaleWriter.Complete(context, new NewSale(
            at, user, _f.CurrencyId, _f.LocationId, 0, 0, "Excluded", total, 0, 0, total,
            [new NewSaleLine(_f.VariantA, quantity, Scaled.From(25m), Scaled.From(10m))],
            [new NewPayment(method, _f.CurrencyId, total, Scaled.Factor, total)]));
    }

    private static SalesQuery Query(SalesFilter? filter = null, SalesSort sort = SalesSort.Date, bool descending = true, int? only = null) =>
        new(filter ?? new SalesFilter(), sort, descending, only);

    private static List<int> Walk(EstoqDbContext context, SalesQuery query, int size)
    {
        var seen = new List<int>();
        PageCursor? cursor = null;
        while (true)
        {
            var page = SalesQueries.Page(context, query, cursor, seen.Count, size);
            seen.AddRange(page.Rows.Select(s => s.SaleId));
            if (!page.HasMore)
            {
                return seen;
            }

            cursor = page.Next;
        }
    }

    private static DateOnly LocalDay(DateTime utc) => DateOnly.FromDateTime(utc.ToLocalTime());

    [Fact]
    public void Date_order_pages_by_keyset_newest_first_and_oldest_first()
    {
        using var context = _db.Context();
        Assert.Equal(_saleIds.AsEnumerable().Reverse(), Walk(context, Query(), 1));
        Assert.Equal(_saleIds.AsEnumerable().Reverse(), Walk(context, Query(), 3));
        // Oldest first: equal times (none here) would still come newest id first, so this is the plain reverse.
        Assert.Equal(_saleIds, Walk(context, Query(descending: false), 2));
    }

    [Fact]
    public void Keyset_paging_keeps_ties_on_the_same_time_apart()
    {
        using var context = _db.Context();
        for (var i = 0; i < 8; i++)
        {
            Add(context, _f.UserId, 1, _f.Now.AddDays(10), 1);
        }

        var expected = context.Sales.AsNoTracking().OrderByDescending(s => s.SoldAt).ThenByDescending(s => s.SaleId).Select(s => s.SaleId).ToList();
        Assert.Equal(expected, Walk(context, Query(), 3));
    }

    [Fact]
    public void Other_sorts_page_by_offset_over_a_total_order()
    {
        using var context = _db.Context();
        var byTotal = Walk(context, Query(sort: SalesSort.Total, descending: true), 1);
        Assert.Equal(4, byTotal.Count);
        Assert.Equal(_saleIds[3], byTotal[0]); // 75.00
        Assert.Equal(_saleIds[1], byTotal[1]); // 50.00
        Assert.Equal(byTotal, Walk(context, Query(sort: SalesSort.Total, descending: true), 3));

        var byStaff = Walk(context, Query(sort: SalesSort.Staff, descending: false), 2);
        var lastStaff = byStaff[^1];
        var firstStaff = byStaff[0];
        Assert.Equal(_f.UserId, context.Sales.Single(s => s.SaleId == lastStaff).UserId); // Casey before Test Owner
        Assert.Equal(_casey, context.Sales.Single(s => s.SaleId == firstStaff).UserId);

        var byStatus = Walk(context, Query(sort: SalesSort.Status, descending: true), 2);
        Assert.Equal(_saleIds[3], byStatus[0]); // Voided sorts last ascending, first descending
    }

    [Fact]
    public void Filters_match_dates_methods_staff_and_search_in_sql()
    {
        using var context = _db.Context();
        var day1 = LocalDay(_f.Now.AddDays(1));
        Assert.Equal([_saleIds[2], _saleIds[1]], Walk(context, Query(new SalesFilter(Dates: new DateRange(day1, day1))), 5));
        Assert.Equal([_saleIds[3], _saleIds[1]], Walk(context, Query(new SalesFilter(Methods: [CorePaymentMethod.Card])), 5));
        Assert.Equal([_saleIds[2], _saleIds[1]], Walk(context, Query(new SalesFilter(StaffNames: ["Casey Cashier"])), 5));
        Assert.Equal(4, SalesQueries.Count(context, Query(new SalesFilter(Text: "tst-1"))));
        Assert.Equal(2, SalesQueries.Count(context, Query(new SalesFilter(Text: "casey"))));
        Assert.Equal(1, SalesQueries.Count(context, Query(new SalesFilter(Text: "S-" + context.Sales.Single(s => s.SaleId == _saleIds[0]).ReceiptNumber))));
        Assert.Equal(0, SalesQueries.Count(context, Query(new SalesFilter(Text: "%"))));
        Assert.Equal(4, SalesQueries.Count(context, Query(new SalesFilter(Text: "  "))));
    }

    [Fact]
    public void A_cashier_sees_only_their_own_sales()
    {
        using var context = _db.Context();
        Assert.Equal([_saleIds[2], _saleIds[1]], Walk(context, Query(only: _casey), 5));
        Assert.Equal(["Casey Cashier"], SalesQueries.StaffNames(context, _casey));
        Assert.Equal(["Casey Cashier", "Test Owner"], SalesQueries.StaffNames(context, null));
    }

    [Fact]
    public void Kpi_figures_are_aggregates_over_every_match_and_leave_out_voided_sales()
    {
        using var context = _db.Context();
        var all = SalesQueries.Summary(context, Query());
        Assert.Equal(3, all.Transactions);
        Assert.Equal(4, all.ItemsSold);
        Assert.Equal(100m, all.TotalSales);
        Assert.Equal(60m, all.GrossProfit); // 100.00 - 0 tax - 4 x 10.00 cost
        Assert.Equal(33.33m, all.AverageSale);

        var casey = SalesQueries.Summary(context, Query(new SalesFilter(StaffNames: ["Casey Cashier"])));
        Assert.Equal((2, 3, 75m), (casey.Transactions, casey.ItemsSold, casey.TotalSales));
        Assert.Equal(default, SalesQueries.Summary(context, Query(new SalesFilter(Text: "nothing"))));
    }

    [Fact]
    public void Receipt_search_finds_by_number_with_the_total()
    {
        using var context = _db.Context();
        var (rows, total) = SalesQueries.FindReceipts(context, null, "S-00000", 2);
        Assert.Equal(2, rows.Count);
        Assert.Equal(4, total);
        Assert.Equal(2, SalesQueries.FindReceipts(context, _casey, "S-", 5).Total);
    }

    [Fact]
    public void Export_batches_cover_the_whole_filtered_set_once()
    {
        using var context = _db.Context();
        Assert.Equal(_saleIds.AsEnumerable().Reverse(), SalesQueries.Batches(context, Query(), 3).Select(s => s.SaleId));
        Assert.Equal([_saleIds[2], _saleIds[1]], SalesQueries.Batches(context, Query(new SalesFilter(StaffNames: ["Casey Cashier"])), 1).Select(s => s.SaleId));
    }

    // Movements: each sale wrote one "sale" movement of -quantity.

    private static MovementQuery Moves(MovementFilter? filter = null, MovementSort sort = MovementSort.Date, bool descending = true, IReadOnlyList<MovementKind>? order = null) =>
        new(filter ?? new MovementFilter(), sort, descending, order);

    private static List<long> WalkMoves(EstoqDbContext context, MovementQuery query, int size)
    {
        var seen = new List<long>();
        PageCursor? cursor = null;
        while (true)
        {
            var page = MovementQueries.Page(context, query, cursor, seen.Count, size);
            seen.AddRange(page.Rows.Select(l => l.Movement.MovementId));
            if (!page.HasMore)
            {
                return seen;
            }

            cursor = page.Next;
        }
    }

    [Fact]
    public void Movements_page_by_keyset_and_by_offset()
    {
        using var context = _db.Context();
        var expected = context.StockMovements.AsNoTracking().OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.MovementId).Select(m => m.MovementId).ToList();
        Assert.Equal(4, expected.Count);
        Assert.Equal(expected, WalkMoves(context, Moves(), 1));
        Assert.Equal(expected, WalkMoves(context, Moves(), 3));
        Assert.Equal(expected.AsEnumerable().Reverse(), WalkMoves(context, Moves(descending: false), 2));

        var byQuantity = WalkMoves(context, Moves(sort: MovementSort.Quantity, descending: false), 2);
        var smallest = byQuantity[0];
        Assert.Equal(-3, context.StockMovements.Single(m => m.MovementId == smallest).ChangeQuantity);
        Assert.Equal(4, byQuantity.Distinct().Count());
        Assert.Equal(4, WalkMoves(context, Moves(sort: MovementSort.Staff), 3).Count);
        Assert.Equal(4, WalkMoves(context, Moves(sort: MovementSort.Product), 3).Count);
        Assert.Equal(4, WalkMoves(context, Moves(sort: MovementSort.Reference), 3).Count);
    }

    [Fact]
    public void Movement_filters_search_and_figures_run_in_sql()
    {
        using var context = _db.Context();
        Assert.Equal(4, MovementQueries.Count(context, new MovementFilter(Kinds: [MovementKind.Sale])));
        Assert.Equal(0, MovementQueries.Count(context, new MovementFilter(Kinds: [MovementKind.Added])));
        Assert.Equal(2, MovementQueries.Count(context, new MovementFilter(StaffNames: ["Casey Cashier"])));
        Assert.Equal(4, MovementQueries.Count(context, new MovementFilter(Text: "tst-1")));
        Assert.Equal(4, MovementQueries.Count(context, new MovementFilter(Text: "shirt")));
        Assert.Equal(2, MovementQueries.Count(context, new MovementFilter(Text: "CASEY")));
        Assert.Equal(0, MovementQueries.Count(context, new MovementFilter(Text: "%")));
        var secondReceipt = context.Sales.Single(s => s.SaleId == _saleIds[1]).ReceiptNumber;
        Assert.Equal(1, MovementQueries.Count(context, new MovementFilter(Text: secondReceipt)));
        Assert.Single(MovementQueries.Page(context, new MovementQuery(new MovementFilter(Text: secondReceipt)), null, 0, 10).Rows);
        Assert.Equal(2, MovementQueries.Count(context, new MovementFilter(Text: "casey", Kinds: [MovementKind.Sale])));

        var day1 = LocalDay(_f.Now.AddDays(1));
        Assert.Equal(2, MovementQueries.Count(context, new MovementFilter(Dates: new DateRange(day1, day1))));

        var summary = MovementQueries.Summary(context, new MovementFilter());
        Assert.Equal(new MovementSummary(4, 0, 7, -7), summary);
        Assert.Equal(default, MovementQueries.Summary(context, new MovementFilter(Text: "nothing")));
    }

    [Fact]
    public void Type_sort_follows_the_order_given()
    {
        using var context = _db.Context();
        var order = Enum.GetValues<MovementKind>().Reverse().ToList();
        Assert.Equal(4, WalkMoves(context, Moves(sort: MovementSort.Type, order: order), 2).Count);
    }

    [Fact]
    public void Position_of_a_movement_counts_the_rows_before_it()
    {
        using var context = _db.Context();
        var newestFirst = MovementQueries.Page(context, Moves(), null, 0, 10).Rows.Select(l => l.Movement.MovementId).ToList();
        for (var index = 0; index < newestFirst.Count; index++)
        {
            Assert.Equal(index, MovementQueries.PositionOf(context, new MovementFilter(), newestFirst[index]));
        }

        Assert.Null(MovementQueries.PositionOf(context, new MovementFilter(), 99999));
        Assert.Null(MovementQueries.PositionOf(context, new MovementFilter(Kinds: [MovementKind.Lost]), newestFirst[0]));
    }
}
