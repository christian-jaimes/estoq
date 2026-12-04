using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;

namespace Estoq.App.Services;

/// <summary>What the KPI cards and the footer need for one set of filters: the figures and how many sales match.</summary>
public readonly record struct SalesFigures(SalesSummary Summary, int Matches);

/// <summary>
/// The saved sales the Sales page lists (docs/features/sales.md), read from the database a page at a time. Filters, search, sort and the KPI
/// figures run in SQL; the signed-in person's role decides which sales are visible (managers and owners the whole shop, cashiers their own).
/// </summary>
public interface ISalesService
{
    /// <summary>The currency every amount in <see cref="SaleRecord"/> is expressed in.</summary>
    string BaseCurrency { get; }

    /// <summary>
    /// One page of sales. Date order continues after <paramref name="after"/> (the cursor the previous page returned); the other sorts skip
    /// <paramref name="offset"/> rows. Reads only what the page needs, so it is quick enough for the UI thread.
    /// </summary>
    PageResult<SaleRecord> GetPage(SalesQuery query, PageCursor? after, int offset, int size);

    /// <summary>The newest sales whose receipt number contains the text (the top bar search), and how many match in all.</summary>
    (IReadOnlyList<SaleRecord> Rows, int Total) FindReceipts(string text, int limit);

    /// <summary>The KPI figures and the match count: aggregates over every matching sale, slower than a page, so call it off the UI thread.</summary>
    SalesFigures GetFigures(SalesQuery query);

    /// <summary>Every sale the filters match in the table's order, read lazily in batches (the CSV export). Enumerate off the UI thread.</summary>
    IEnumerable<SaleRecord> Export(SalesQuery query);

    /// <summary>The staff who have made sales the person may see, for the staff filter.</summary>
    IReadOnlyList<string> GetStaffNames();

    /// <summary>Audit entry for an export: who exported how many rows and when.</summary>
    void RecordExport(int rowCount);
}
