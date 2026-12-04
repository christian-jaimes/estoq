using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;

namespace Estoq.App.Services;

/// <summary>
/// The saved sales the Sales page lists, read from the database a page at a time (docs/technical/data-layer.md, "Paging"). Role visibility is
/// applied here, in the query: managers and owners see the shop, cashiers only their own sales and never cost prices.
/// </summary>
public sealed class DbSalesService(IAppDatabase database, IStaffRepository staff, ISettingsService settings, IActorProvider actors) : ISalesService
{
    private const int ExportBatch = 500;

    public string BaseCurrency => settings.GetStore().BaseCurrency;

    public PageResult<SaleRecord> GetPage(SalesQuery query, PageCursor? after, int offset, int size)
    {
        if (Scoped(query) is not { } scoped)
        {
            return new PageResult<SaleRecord>([], false, null);
        }

        using var context = database.Open();
        var page = SalesQueries.Page(context, scoped, after, offset, size);
        var showCosts = ActionGuard.CanSeeCosts(actors.Current);
        return new PageResult<SaleRecord>(Records(context, page.Rows, showCosts), page.HasMore, page.Next);
    }

    public (IReadOnlyList<SaleRecord> Rows, int Total) FindReceipts(string text, int limit)
    {
        var actor = actors.Current;
        var scope = ActionGuard.ReadScope(actor, Permission.ViewSalesHistory);
        if (scope is not (Access.Yes or Access.Own))
        {
            return ([], 0);
        }

        using var context = database.Open();
        var (sales, total) = SalesQueries.FindReceipts(context, scope == Access.Own ? actor.UserId : null, text, limit);
        return (Records(context, sales, ActionGuard.CanSeeCosts(actor)), total);
    }

    public SalesFigures GetFigures(SalesQuery query)
    {
        if (Scoped(query) is not { } scoped)
        {
            return default;
        }

        using var context = database.Open();
        return new SalesFigures(SalesQueries.Summary(context, scoped), SalesQueries.Count(context, scoped));
    }

    public IEnumerable<SaleRecord> Export(SalesQuery query)
    {
        if (Scoped(query) is not { } scoped)
        {
            yield break;
        }

        using var context = database.Open();
        var showCosts = ActionGuard.CanSeeCosts(actors.Current);
        foreach (var batch in SalesQueries.Batches(context, scoped, ExportBatch).Chunk(ExportBatch))
        {
            foreach (var record in Records(context, batch, showCosts))
            {
                yield return record;
            }
        }
    }

    public IReadOnlyList<string> GetStaffNames()
    {
        var actor = actors.Current;
        var scope = ActionGuard.ReadScope(actor, Permission.ViewSalesHistory);
        if (scope is not (Access.Yes or Access.Own))
        {
            return [];
        }

        using var context = database.Open();
        return SalesQueries.StaffNames(context, scope == Access.Own ? actor.UserId : null);
    }

    public void RecordExport(int rowCount)
    {
        // The export itself is guarded and audited where the file is written (CsvExportService).
    }

    /// <summary>The query limited to what the signed-in person may read, or null when they may read no sales.</summary>
    private SalesQuery? Scoped(SalesQuery query)
    {
        var actor = actors.Current;
        return ActionGuard.ReadScope(actor, Permission.ViewSalesHistory) switch
        {
            Access.Yes => query with { OnlyUserId = null },
            Access.Own => query with { OnlyUserId = actor.UserId },
            _ => null,
        };
    }

    private List<SaleRecord> Records(EstoqDbContext context, IReadOnlyList<Sale> sales, bool showCosts) =>
        [.. DbSaleLedger.Map(context, [.. sales]).Select(sale => new SaleRecord(
            "S-" + sale.ReceiptNumber,
            sale.SoldAt,
            staff.NameOf(sale.StaffId),
            sale.Status,
            [.. sale.Lines.Select(line => new SaleLineRecord(line.Name, line.Sku, line.Variant, line.Quantity, line.UnitPrice, showCosts ? line.UnitCost : 0m))],
            sale.DiscountPercent,
            sale.TaxPercent,
            sale.Totals,
            sale.Payments))];
}
