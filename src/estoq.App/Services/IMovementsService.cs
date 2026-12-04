using Estoq.Core.Movements;
using Estoq.Infrastructure.Persistence;

namespace Estoq.App.Services;

/// <summary>What the KPI cards and the footer need for one set of filters: the figures and how many movements match.</summary>
public readonly record struct MovementFigures(MovementSummary Summary, int Matches);

/// <summary>
/// The stock movements with the article they moved, for the Movements page (docs/features/movements.md), read from the database a page at a time.
/// Filters, search, sort and the KPI figures run in SQL.
/// </summary>
public interface IMovementsService
{
    /// <summary>The currency every price in <see cref="MovementRecord"/> is expressed in.</summary>
    string BaseCurrency { get; }

    /// <summary>
    /// One page of movements. Date order continues after <paramref name="after"/> (the cursor the previous page returned); the other sorts skip
    /// <paramref name="offset"/> rows. Reads only what the page needs, so it is quick enough for the UI thread.
    /// </summary>
    PageResult<MovementRecord> GetPage(MovementQuery query, PageCursor? after, int offset, int size);

    /// <summary>The KPI figures and the match count: aggregates over every matching movement, slower than a page, so call it off the UI thread.</summary>
    MovementFigures GetFigures(MovementFilter filter);

    /// <summary>Every movement the filters match in the table's order, read lazily in batches (the CSV export). Enumerate off the UI thread.</summary>
    IEnumerable<MovementRecord> Export(MovementQuery query);

    /// <summary>How many movements come before this one (newest first) among those the filters match, or null when it is not listed.</summary>
    int? PositionOf(MovementFilter filter, string movementId);

    /// <summary>The staff named on at least one movement, for the staff filter.</summary>
    IReadOnlyList<string> GetStaffNames();
}
