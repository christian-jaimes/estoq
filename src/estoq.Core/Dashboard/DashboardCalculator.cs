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

public sealed record CategoryShare(string Category, decimal Amount, decimal Share);

public sealed record TopProduct(int Rank, string ArticleId, string Name, string Sku, int Units, decimal Sales);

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

    /// <summary>Sales per category, biggest first.</summary>
    public static IReadOnlyList<CategoryShare> ByCategory(IEnumerable<DashboardLine> lines, DatePeriod period, TaxRate rate, TaxMode mode)
    {
        var sold = InPeriod(lines, period).Where(line => !line.IsReturn).ToList();
        var total = sold.Sum(line => Gross(line, rate, mode));
        return [.. sold.GroupBy(line => line.Category, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Category: group.Key, Amount: group.Sum(line => Gross(line, rate, mode))))
            .OrderByDescending(item => item.Amount).ThenBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
            .Select(item => new CategoryShare(item.Category, item.Amount, total == 0m ? 0m : item.Amount / total))];
    }

    /// <summary>The best sellers by units (ties by sales, then name), ranked from 1.</summary>
    public static IReadOnlyList<TopProduct> TopProducts(IEnumerable<DashboardLine> lines, DatePeriod period, TaxRate rate, TaxMode mode, int count = 5)
    {
        var ranked = InPeriod(lines, period).Where(line => !line.IsReturn)
            .GroupBy(line => line.ArticleId, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Line: group.First(), Units: group.Sum(line => line.Units), Sales: group.Sum(line => Gross(line, rate, mode))))
            .OrderByDescending(item => item.Units).ThenByDescending(item => item.Sales).ThenBy(item => item.Line.Name, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToList();
        return [.. ranked.Select((item, index) => new TopProduct(index + 1, item.Line.ArticleId, item.Line.Name, item.Line.Sku, item.Units, item.Sales))];
    }

    private static DateOnly EndOfWeek(DateOnly day) => day.AddDays((7 - (int)day.DayOfWeek) % 7);
}
