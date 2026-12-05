using Estoq.Core.Dashboard;

namespace Estoq.App.Services;

/// <summary>The transaction and stock data behind the dashboard. Every figure is computed from it in Estoq.Core, never here.</summary>
public interface IDashboardService
{
    /// <summary>
    /// The sale and return lines dated inside <paramref name="window"/> (null for every line on record). The dashboard asks for the period on
    /// screen and the one before it, so a store with years of sales still reads only what the figures use. Read again when a sale or movement
    /// has been recorded since the last call, so a sale rung up a moment ago shows.
    /// </summary>
    IReadOnlyList<DashboardLine> LoadLines(DatePeriod? window = null);

    /// <summary>How many active articles are low on stock: above zero and at or below <paramref name="threshold"/>.</summary>
    int CountLowStock(int threshold);
}
