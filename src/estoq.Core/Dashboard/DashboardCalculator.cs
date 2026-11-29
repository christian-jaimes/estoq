using Estoq.Core.Sales;
using Estoq.Core.Setup;

namespace Estoq.Core.Dashboard;

/// <param name="Transactions">Sales rung up.</param>
/// <param name="GrossProfit">Amount before tax minus the cost of the goods, for what was sold less what came back.</param>
public sealed record DashboardTotals(int Transactions, decimal Sales, decimal Refunds, int ItemsSold, decimal GrossProfit)
{
    public static DashboardTotals Empty { get; } = new(0, 0m, 0m, 0, 0m);
}

public enum SeriesGranularity
{
    Hourly,
    Daily,
    Weekly,
    Monthly,
}

/// <summary>
/// One point of sales over time. <paramref name="From"/> is the start of its bucket (the hour for Hourly, otherwise midnight of the first day)
/// and <paramref name="To"/> the last day it covers (midnight of that day; the same hour as From for Hourly).
/// </summary>
public sealed record SeriesPoint(DateTime From, DateTime To, decimal Amount);

public sealed record BrandSales(int Rank, string Brand, int Units, decimal Sales);

/// <summary>
/// The dashboard figures. Pure functions over <see cref="DashboardLine"/>s. Amounts are in the store's default currency.
/// "Sales" is what customers paid (tax included), before refunds; refunds are shown beside it, not subtracted from it.
/// Gross profit is on the amount before tax, after the cost of the goods, for what was sold minus what came back.
/// </summary>
public static class DashboardCalculator
{
    /// <summary>What the customer pays for a line: the listed price, plus tax when prices are listed without it.</summary>
    public static decimal Gross(DashboardLine line, TaxRate rate, TaxMode mode)
    {
        var listed = line.UnitPrice * line.Units;
        return Money.Round(mode == TaxMode.Included ? listed : listed * (1m + rate.Fraction));
    }

    /// <summary>The line's amount before tax.</summary>
    public static decimal Net(DashboardLine line, TaxRate rate, TaxMode mode)
    {
        var listed = line.UnitPrice * line.Units;
        return Money.Round(mode == TaxMode.Included ? listed / (1m + rate.Fraction) : listed);
    }

    private static decimal Margin(DashboardLine line, TaxRate rate, TaxMode mode) =>
        Net(line, rate, mode) - Money.Round(line.UnitCost * line.Units);

    public static IReadOnlyList<DashboardLine> InPeriod(IEnumerable<DashboardLine> lines, DatePeriod period) =>
        [.. lines.Where(line => period.Contains(line.At))];

    /// <summary>Keeps only one person's lines. A line with no seller never counts as anyone's own.</summary>
    public static IReadOnlyList<DashboardLine> OwnedBy(IEnumerable<DashboardLine> lines, string seller) =>
        [.. lines.Where(line => line.Seller.Length > 0 && string.Equals(line.Seller, seller, StringComparison.OrdinalIgnoreCase))];

    /// <summary>
    /// The lines of the given product types (case-insensitive); an empty set means no filter. Every figure is then built from these lines only: a receipt
    /// counts as a transaction when it holds at least one line of the types, and amounts and units come from those lines alone, for the period and the
    /// previous one alike.
    /// </summary>
    public static IReadOnlyList<DashboardLine> FilterByTypes(IEnumerable<DashboardLine> lines, IReadOnlyCollection<string> types)
    {
        if (types.Count == 0)
        {
            return [.. lines];
        }

        var wanted = new HashSet<string>(types, StringComparer.OrdinalIgnoreCase);
        return [.. lines.Where(line => wanted.Contains(line.ProductType))];
    }

    public static DashboardTotals Totals(IEnumerable<DashboardLine> lines, DatePeriod period, TaxRate rate, TaxMode mode)
    {
        var inPeriod = InPeriod(lines, period);
        var sold = inPeriod.Where(line => !line.IsReturn).ToList();
        var returned = inPeriod.Where(line => line.IsReturn).ToList();
        if (sold.Count == 0 && returned.Count == 0)
        {
            return DashboardTotals.Empty;
        }

        return new DashboardTotals(
            sold.Select(line => line.Transaction).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            sold.Sum(line => Gross(line, rate, mode)),
            returned.Sum(line => Gross(line, rate, mode)),
            sold.Sum(line => line.Units),
            sold.Sum(line => Margin(line, rate, mode)) - returned.Sum(line => Margin(line, rate, mode)));
    }

    /// <summary>Change against the previous period as a percentage (12.5 means +12.5 %). Null when there is nothing before to compare with.</summary>
    public static decimal? PercentChange(decimal current, decimal previous) =>
        previous == 0m ? null : Math.Round((current - previous) / Math.Abs(previous) * 100m, 1, MidpointRounding.AwayFromZero);

    /// <summary>The granularities that make sense for a period, in the order Hourly, Daily, Weekly, Monthly. A single day is Hourly only; short ranges are never Weekly or Monthly.</summary>
    public static IReadOnlyList<SeriesGranularity> AvailableGranularities(DatePeriod period)
    {
        var days = period.Days;
        var available = new List<SeriesGranularity>();
        if (days == 1)
        {
            available.Add(SeriesGranularity.Hourly);
        }

        if (days is >= 2 and <= 92)
        {
            available.Add(SeriesGranularity.Daily);
        }

        if (days >= 14)
        {
            available.Add(SeriesGranularity.Weekly);
        }

        if (days >= 60)
        {
            available.Add(SeriesGranularity.Monthly);
        }

        return available;
    }

    /// <summary>The granularity shown first for a period: Hourly for a day, Daily up to 31 days, Weekly up to 179, Monthly from 180.</summary>
    public static SeriesGranularity DefaultGranularity(DatePeriod period) => period.Days switch
    {
        1 => SeriesGranularity.Hourly,
        <= 31 => SeriesGranularity.Daily,
        < 180 => SeriesGranularity.Weekly,
        _ => SeriesGranularity.Monthly,
    };

    /// <summary>Sales per hour of the single day, per day, per calendar week (Monday to Sunday) or per calendar month, the last two clipped to the period, with a point for every empty bucket.</summary>
    public static IReadOnlyList<SeriesPoint> SalesOverTime(
        IEnumerable<DashboardLine> lines, DatePeriod period, SeriesGranularity granularity, TaxRate rate, TaxMode mode)
    {
        var sold = InPeriod(lines, period).Where(line => !line.IsReturn).ToList();
        var points = new List<SeriesPoint>();
        if (granularity == SeriesGranularity.Hourly)
        {
            var day = period.Start.ToDateTime(TimeOnly.MinValue);
            for (var hour = 0; hour < 24; hour++)
            {
                var from = day.AddHours(hour);
                points.Add(new SeriesPoint(from, from, sold.Where(line => line.At >= from && line.At < from.AddHours(1)).Sum(line => Gross(line, rate, mode))));
            }

            return points;
        }

        var start = period.Start;
        while (start <= period.End)
        {
            var natural = granularity switch
            {
                SeriesGranularity.Daily => start,
                SeriesGranularity.Weekly => EndOfWeek(start),
                _ => new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month)),
            };
            var end = natural < period.End ? natural : period.End;
            var bucket = new DatePeriod(start, end);
            points.Add(new SeriesPoint(start.ToDateTime(TimeOnly.MinValue), end.ToDateTime(TimeOnly.MinValue), sold.Where(line => bucket.Contains(line.At)).Sum(line => Gross(line, rate, mode))));
            start = end.AddDays(1);
        }

        return points;
    }

    /// <summary>
    /// Sales per product type in the period, the biggest first (then by name): the same amount as the Sales figure (what customers paid, returns not subtracted),
    /// so the types add up to it; the units are those sold. Lines without a product type are left out. Shares add up to 1 (before display rounding); no sales gives an empty list.
    /// </summary>
    public static IReadOnlyList<TypeShare> SalesByType(IEnumerable<DashboardLine> lines, DatePeriod period, TaxRate rate, TaxMode mode)
    {
        var groups = InPeriod(lines, period).Where(line => !line.IsReturn && line.ProductType.Length > 0)
            .GroupBy(line => line.ProductType, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Type: group.First().ProductType, Amount: group.Sum(line => Gross(line, rate, mode)), Units: group.Sum(line => line.Units)))
            .Where(item => item.Amount > 0m)
            .OrderByDescending(item => item.Amount).ThenBy(item => item.Type, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var total = groups.Sum(item => item.Amount);
        return [.. groups.Select(item => new TypeShare(item.Type, item.Amount, item.Units, item.Amount / total))];
    }

    /// <summary>The best selling brands by units (ties by sales, then name), ranked from 1. Returns do not count and lines without a brand are left out.</summary>
    public static IReadOnlyList<BrandSales> TopBrands(IEnumerable<DashboardLine> lines, DatePeriod period, TaxRate rate, TaxMode mode, int count = 5)
    {
        var ranked = InPeriod(lines, period).Where(line => !line.IsReturn && line.Brand.Length > 0)
            .GroupBy(line => line.Brand, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Brand: group.First().Brand, Units: group.Sum(line => line.Units), Sales: group.Sum(line => Gross(line, rate, mode))))
            .OrderByDescending(item => item.Units).ThenByDescending(item => item.Sales).ThenBy(item => item.Brand, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToList();
        return [.. ranked.Select((item, index) => new BrandSales(index + 1, item.Brand, item.Units, item.Sales))];
    }

    private static DateOnly EndOfWeek(DateOnly day) => day.AddDays((7 - (int)day.DayOfWeek) % 7);
}
