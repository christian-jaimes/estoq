using Estoq.Core.Movements;

namespace Estoq.App.Services;

/// <summary>
/// Every stock movement with the article it moved, for the Movements page (docs/features/movements.md). The sample implementation reads
/// <c>dummy_stock_movements.csv</c> (facts) and <c>dummy_article.csv</c> (dimension) fresh on each call, so sales, returns, adjustments
/// and added products made in the pop-ups show up at once; the back end replaces it with the database.
/// </summary>
public interface IMovementsService
{
    /// <summary>The currency every price in <see cref="MovementRecord"/> is expressed in.</summary>
    string BaseCurrency { get; }

    /// <summary>All movements, unordered. Filtering and sorting are done by <see cref="MovementsHistory"/>.</summary>
    IReadOnlyList<MovementRecord> GetMovements();

    /// <summary>The staff named on at least one movement, for the staff filter.</summary>
    IReadOnlyList<string> GetStaffNames();
}
