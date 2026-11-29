namespace Estoq.Core.Dashboard;

/// <summary>
/// One bucket of the sales-over-time series that the user picked: an hour, a day, a week (Monday to Sunday) or a month, clipped to the period like the series is.
/// <paramref name="From"/> and <paramref name="To"/> are those of the <see cref="SeriesPoint"/> (the hour itself for Hourly, otherwise midnight of the first and last day).
/// </summary>
public sealed record TimeBucket(SeriesGranularity Granularity, DateTime From, DateTime To)
{
    /// <summary>The first moment of the bucket.</summary>
    public DateTime Start => From;

    /// <summary>The first moment after the bucket.</summary>
    public DateTime EndExclusive => Granularity == SeriesGranularity.Hourly ? From.AddHours(1) : To.Date.AddDays(1);

    /// <summary>The days the bucket touches (one day for Hourly); the period its figures are built over.</summary>
    public DatePeriod Days => new(DateOnly.FromDateTime(From), DateOnly.FromDateTime(To));

    /// <summary>
    /// The bucket right before this one, for the "change against" figures: the previous hour or day, or for a week or a month the span of the same length
    /// that ends the day before it starts (as the period comparison does).
    /// </summary>
    public TimeBucket Previous()
    {
        if (Granularity == SeriesGranularity.Hourly)
        {
            return this with { From = From.AddHours(-1), To = From.AddHours(-1) };
        }

        var days = (To.Date - From.Date).Days + 1;
        return this with { From = From.Date.AddDays(-days), To = From.Date.AddDays(-1) };
    }

    /// <summary>True when the point of a series is this bucket (same granularity and start).</summary>
    public bool IsPoint(SeriesGranularity granularity, SeriesPoint point) => Granularity == granularity && From == point.From;

    public static TimeBucket Of(SeriesGranularity granularity, SeriesPoint point) => new(granularity, point.From, point.To);
}

/// <summary>The dimensions a dashboard can be filtered by; each is chosen in its own visualization.</summary>
public enum FilterDimension
{
    Time,
    Brand,
    Type,
}

/// <summary>
/// What the user picked across the dashboard's visualizations: a time bucket (trendline), one brand (top brands) and a set of product types (stock bar,
/// several for its "other" group). The picks combine (every one must hold). A visualization shows the data filtered by the OTHER dimensions only (see
/// <see cref="Without"/>), so it keeps showing everything it lets the user pick from; the KPI cards use all of them.
/// </summary>
public sealed record DashboardFilter(TimeBucket? Time = null, string? Brand = null, IReadOnlyList<string>? Types = null)
{
    public static DashboardFilter None { get; } = new();

    public bool IsEmpty => Time is null && Brand is null && (Types is null || Types.Count == 0);

    public bool Has(FilterDimension dimension) => dimension switch
    {
        FilterDimension.Time => Time is not null,
        FilterDimension.Brand => Brand is not null,
        _ => Types is { Count: > 0 },
    };

    /// <summary>This filter without one dimension: what the visualization of that dimension is filtered by.</summary>
    public DashboardFilter Without(FilterDimension dimension) => dimension switch
    {
        FilterDimension.Time => this with { Time = null },
        FilterDimension.Brand => this with { Brand = null },
        _ => this with { Types = null },
    };

    /// <summary>The sale and return lines that pass every active dimension.</summary>
    public IReadOnlyList<DashboardLine> Apply(IEnumerable<DashboardLine> lines)
    {
        var result = lines;
        if (Time is { } time)
        {
            result = result.Where(line => line.At >= time.Start && line.At < time.EndExclusive);
        }

        if (Brand is { } brand)
        {
            result = result.Where(line => string.Equals(line.Brand, brand, StringComparison.OrdinalIgnoreCase));
        }

        return DashboardCalculator.FilterByTypes(result, Types ?? []);
    }

    /// <summary>
    /// The stock that passes the filter. Stock on hand is the position today, so a time bucket does not change it, and the stock bar is the product
    /// type selector (it is filtered by the brand only).
    /// </summary>
    public IReadOnlyList<StockOnHand> ApplyToStock(IEnumerable<StockOnHand> stock) =>
        Brand is { } brand ? [.. stock.Where(level => string.Equals(level.Brand, brand, StringComparison.OrdinalIgnoreCase))] : [.. stock];
}
