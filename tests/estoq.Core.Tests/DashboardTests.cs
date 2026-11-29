using Estoq.Core.Dashboard;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Core.Setup;
using Xunit;

namespace Estoq.Core.Tests;

public class DashboardTests
{
    private static readonly TaxRate Sixteen = TaxRate.TryCreate(16m, out var rate) ? rate : default;
    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;
    private static readonly DateOnly Today = new(2026, 11, 18); // a Wednesday
    private static readonly DatePeriod Month = new(new DateOnly(2026, 11, 1), Today);
    private static readonly DatePeriod Last7 = new(Today.AddDays(-6), Today);

    private static DashboardLine Sale(string transaction, string day, string article, int units, decimal price, decimal cost,
        string brand = "Acme", string seller = "", string productType = "Tops") =>
        new(transaction, DateTime.Parse(day + " 10:00", Invariant), brand, productType, seller, units, price, cost, false);

    private static DashboardLine Return(string transaction, string day, string article, int units, decimal price, decimal cost, string productType = "Tops") =>
        new(transaction, DateTime.Parse(day + " 12:00", Invariant), "Acme", productType, "", units, price, cost, true);

    [Theory]
    [InlineData("2026-11-18", "2026-11-18", "2026-11-18", "2026-11-18")] // today
    [InlineData("2026-11-16", "2026-11-22", "2026-11-16", "2026-11-18")] // this week: ends today, not Sunday
    [InlineData("2026-11-01", "2026-11-30", "2026-11-01", "2026-11-18")] // this month
    [InlineData("2026-10-01", "2026-10-31", "2026-10-01", "2026-10-31")] // a past range is kept whole
    [InlineData("2026-11-25", "2026-11-30", "2026-11-25", "2026-11-25")] // starts after today: one day
    public void PickedRangeEndsAtToday(string from, string to, string start, string end)
    {
        var period = DatePeriod.From(new DateRange(DateOnly.Parse(from, Invariant), DateOnly.Parse(to, Invariant)), Today);
        Assert.Equal(DateOnly.Parse(start, Invariant), period.Start);
        Assert.Equal(DateOnly.Parse(end, Invariant), period.End);
    }

    [Fact]
    public void PreviousPeriodHasSameLengthAndEndsTheDayBefore()
    {
        var period = Month;
        var previous = period.Previous();
        Assert.Equal(period.Days, previous.Days);
        Assert.Equal(new DateOnly(2026, 10, 31), previous.End);
        Assert.Equal(new DateOnly(2026, 10, 14), previous.Start);
    }

    [Fact]
    public void TotalsCountTransactionsSalesRefundsAndItems()
    {
        var lines = new[]
        {
            Sale("000001", "2026-11-10", "A", 2, 58m, 20m),
            Sale("000001", "2026-11-10", "B", 1, 116m, 50m),
            Sale("000002", "2026-11-11", "A", 1, 58m, 20m),
            Sale("000003", "2026-10-30", "A", 5, 58m, 20m), // outside the period
            Return("000001", "2026-11-12", "A", 1, 58m, 20m),
            Return("000001", "2026-11-12", "B", 1, 116m, 50m),
            Return("000009", "2026-10-20", "A", 1, 58m, 20m), // outside the period
        };
        var totals = DashboardCalculator.Totals(lines, Month, Sixteen, TaxMode.Included);
        Assert.Equal(2, totals.Transactions);
        Assert.Equal(290m, totals.Sales);
        Assert.Equal(174m, totals.Refunds);
        Assert.Equal(4, totals.ItemsSold);
    }

    [Fact]
    public void GrossProfitIsBeforeTaxMinusCostAndReturnsComeOff()
    {
        // 116 including 16 % tax is 100 before tax; cost 40 leaves 60.
        var lines = new[]
        {
            Sale("000001", "2026-11-10", "A", 1, 116m, 40m),
            Return("000001", "2026-11-12", "A", 1, 116m, 40m),
            Sale("000002", "2026-11-12", "B", 1, 116m, 40m),
        };
        var totals = DashboardCalculator.Totals(lines, Month, Sixteen, TaxMode.Included);
        Assert.Equal(232m, totals.Sales);
        Assert.Equal(116m, totals.Refunds);
        Assert.Equal(60m, totals.GrossProfit);
    }

    [Fact]
    public void TotalsFollowThePeriodChosen()
    {
        var lines = new[]
        {
            Sale("1", "2026-11-18", "A", 1, 10m, 4m),
            Sale("2", "2026-11-15", "A", 2, 10m, 4m),
            Sale("3", "2026-11-02", "A", 3, 10m, 4m),
        };
        Assert.Equal(1, DashboardCalculator.Totals(lines, new DatePeriod(Today, Today), Sixteen, TaxMode.Included).Transactions);
        Assert.Equal(2, DashboardCalculator.Totals(lines, Last7, Sixteen, TaxMode.Included).Transactions);
        Assert.Equal(60m, DashboardCalculator.Totals(lines, Month, Sixteen, TaxMode.Included).Sales);
    }

    [Fact]
    public void TaxExcludedAddsTaxToWhatCustomersPay()
    {
        var line = Sale("000001", "2026-11-10", "A", 1, 100m, 40m);
        Assert.Equal(116m, DashboardCalculator.Gross(line, Sixteen, TaxMode.Excluded));
        Assert.Equal(100m, DashboardCalculator.Net(line, Sixteen, TaxMode.Excluded));
        Assert.Equal(100m, DashboardCalculator.Gross(line, Sixteen, TaxMode.Included));
    }

    [Fact]
    public void NoLinesGiveEmptyTotals()
    {
        var totals = DashboardCalculator.Totals([], Month, Sixteen, TaxMode.Included);
        Assert.Equal(DashboardTotals.Empty, totals);
    }

    [Theory]
    [InlineData(112.5, 100, 12.5)]
    [InlineData(90, 100, -10)]
    [InlineData(100, 100, 0)]
    public void PercentChange(double current, double previous, double expected) =>
        Assert.Equal((decimal)expected, DashboardCalculator.PercentChange((decimal)current, (decimal)previous));

    [Fact]
    public void PercentChangeHasNoValueWithoutAPreviousPeriod() =>
        Assert.Null(DashboardCalculator.PercentChange(50m, 0m));

    [Fact]
    public void DailySeriesHasAPointForEveryDayIncludingEmptyOnes()
    {
        var lines = new[] { Sale("1", "2026-11-12", "A", 1, 10m, 4m), Sale("2", "2026-11-14", "A", 2, 10m, 4m) };
        var series = DashboardCalculator.SalesOverTime(lines, Last7, SeriesGranularity.Daily, Sixteen, TaxMode.Included);
        Assert.Equal(7, series.Count);
        Assert.Equal(10m, series[0].Amount);
        Assert.Equal(0m, series[1].Amount);
        Assert.Equal(20m, series[2].Amount);
    }

    [Fact]
    public void WeeklySeriesUsesMondayToSundayClippedToThePeriod()
    {
        // 2026-11-01 is a Sunday: the first bucket is that single day, then Mon 2 to Sun 8, 9 to 15, and 16 to 18.
        var lines = new[]
        {
            Sale("1", "2026-11-01", "A", 1, 10m, 4m),
            Sale("2", "2026-11-03", "A", 1, 20m, 4m),
            Sale("3", "2026-11-08", "A", 1, 5m, 4m),
            Sale("4", "2026-11-17", "A", 1, 7m, 4m),
        };
        var series = DashboardCalculator.SalesOverTime(lines, Month, SeriesGranularity.Weekly, Sixteen, TaxMode.Included);
        Assert.Equal(4, series.Count);
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 11, 1)), (series[0].From, series[0].To));
        Assert.Equal((new DateTime(2026, 11, 2), new DateTime(2026, 11, 8)), (series[1].From, series[1].To));
        Assert.Equal(new DateTime(2026, 11, 18), series[3].To);
        Assert.Equal([10m, 25m, 0m, 7m], series.Select(point => point.Amount));
    }

    private static DatePeriod Days(int count) => new(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1).AddDays(count - 1));

    [Theory]
    [InlineData(1, "Hourly")]
    [InlineData(2, "Daily")]
    [InlineData(13, "Daily")]
    [InlineData(14, "Daily,Weekly")]
    [InlineData(31, "Daily,Weekly")]
    [InlineData(59, "Daily,Weekly")]
    [InlineData(60, "Daily,Weekly,Monthly")]
    [InlineData(92, "Daily,Weekly,Monthly")]
    [InlineData(93, "Weekly,Monthly")]
    [InlineData(365, "Weekly,Monthly")]
    public void GranularitiesFollowThePeriodLength(int days, string expected) =>
        Assert.Equal(expected, string.Join(',', DashboardCalculator.AvailableGranularities(Days(days))));

    [Theory]
    [InlineData(1, SeriesGranularity.Hourly)]
    [InlineData(2, SeriesGranularity.Daily)]
    [InlineData(14, SeriesGranularity.Daily)]
    [InlineData(31, SeriesGranularity.Daily)]
    [InlineData(32, SeriesGranularity.Weekly)]
    [InlineData(60, SeriesGranularity.Weekly)]
    [InlineData(92, SeriesGranularity.Weekly)]
    [InlineData(93, SeriesGranularity.Weekly)]
    [InlineData(179, SeriesGranularity.Weekly)]
    [InlineData(180, SeriesGranularity.Monthly)]
    public void DefaultGranularityFollowsThePeriodLength(int days, SeriesGranularity expected) =>
        Assert.Equal(expected, DashboardCalculator.DefaultGranularity(Days(days)));

    [Fact]
    public void DefaultGranularityIsAlwaysAvailable()
    {
        for (var days = 1; days <= 800; days++)
        {
            Assert.Contains(DashboardCalculator.DefaultGranularity(Days(days)), DashboardCalculator.AvailableGranularities(Days(days)));
        }
    }

    [Fact]
    public void HourlySeriesHas24PointsAndPutsSalesInTheirHour()
    {
        var day = new DatePeriod(new DateOnly(2026, 11, 18), new DateOnly(2026, 11, 18));
        var lines = new[] { Sale("1", "2026-11-18", "A", 1, 10m, 4m), Sale("2", "2026-11-18", "A", 2, 10m, 4m), Sale("3", "2026-11-17", "A", 1, 99m, 4m) };
        var series = DashboardCalculator.SalesOverTime(lines, day, SeriesGranularity.Hourly, Sixteen, TaxMode.Included);
        Assert.Equal(24, series.Count);
        Assert.Equal(new DateTime(2026, 11, 18, 10, 0, 0), series[10].From);
        Assert.Equal(30m, series[10].Amount);
        Assert.Equal(30m, series.Sum(point => point.Amount));
    }

    [Fact]
    public void MonthlySeriesUsesCalendarMonthsClippedToThePeriodIncludingEmptyOnes()
    {
        var period = new DatePeriod(new DateOnly(2026, 9, 15), new DateOnly(2026, 11, 18));
        var lines = new[] { Sale("1", "2026-09-20", "A", 1, 10m, 4m), Sale("2", "2026-11-02", "A", 1, 5m, 4m) };
        var series = DashboardCalculator.SalesOverTime(lines, period, SeriesGranularity.Monthly, Sixteen, TaxMode.Included);
        Assert.Equal(3, series.Count);
        Assert.Equal((new DateTime(2026, 9, 15), new DateTime(2026, 9, 30)), (series[0].From, series[0].To));
        Assert.Equal((new DateTime(2026, 10, 1), new DateTime(2026, 10, 31)), (series[1].From, series[1].To));
        Assert.Equal(new DateTime(2026, 11, 18), series[2].To);
        Assert.Equal([10m, 0m, 5m], series.Select(point => point.Amount));
    }

    [Fact]
    public void TopBrandsRankByUnitsThenSalesThenNameAndStopAtFive()
    {
        var lines = new List<DashboardLine>();
        for (var i = 1; i <= 7; i++)
        {
            lines.Add(Sale("T" + i, "2026-11-10", "ART" + i, i, 10m, 4m, brand: "Brand" + i));
        }

        var top = DashboardCalculator.TopBrands(lines, Month, Sixteen, TaxMode.Included);
        Assert.Equal(["Brand7", "Brand6", "Brand5", "Brand4", "Brand3"], top.Select(item => item.Brand));
        Assert.Equal([1, 2, 3, 4, 5], top.Select(item => item.Rank));
        Assert.Equal(7, top[0].Units);

        // Same units: the bigger sales win, then the name.
        var ties = new[]
        {
            Sale("A", "2026-11-10", "A1", 2, 10m, 4m, brand: "Zeta"),
            Sale("B", "2026-11-10", "B1", 2, 30m, 4m, brand: "Beta"),
            Sale("C", "2026-11-10", "C1", 2, 30m, 4m, brand: "Alpha"),
        };
        Assert.Equal(["Alpha", "Beta", "Zeta"], DashboardCalculator.TopBrands(ties, Month, Sixteen, TaxMode.Included).Select(item => item.Brand));
    }

    [Fact]
    public void TopBrandsGroupCaseInsensitivelyIgnoreReturnsEmptyBrandsAndOtherPeriods()
    {
        var lines = new[]
        {
            Sale("1", "2026-11-10", "A", 2, 10m, 4m, brand: "Levi's"),
            Sale("2", "2026-11-11", "B", 1, 10m, 4m, brand: "LEVI'S"),
            Return("3", "2026-11-12", "A", 2, 10m, 4m), // returns never count
            Sale("4", "2026-11-10", "C", 9, 10m, 4m, brand: ""), // no brand: not shown
            Sale("5", "2026-09-10", "D", 9, 10m, 4m, brand: "Old"), // outside the period
        };
        var top = DashboardCalculator.TopBrands(lines, Month, Sixteen, TaxMode.Included);
        var only = Assert.Single(top);
        Assert.Equal("Levi's", only.Brand);
        Assert.Equal(3, only.Units);
    }

    [Fact]
    public void OwnFiguresKeepOnlyTheSellersLines()
    {
        var lines = new[]
        {
            Sale("1", "2026-11-10", "A", 1, 10m, 4m, seller: "Ana Lopez"),
            Sale("2", "2026-11-10", "A", 1, 10m, 4m, seller: "Marco"),
            Sale("3", "2026-11-10", "A", 1, 10m, 4m), // no seller: nobody's own
        };
        var own = DashboardCalculator.OwnedBy(lines, "ana lopez");
        Assert.Single(own);
        Assert.Equal("1", own[0].Transaction);
    }

    [Fact]
    public void LowStockIsAboveZeroAndAtOrBelowTheThresholdScarcestFirst()
    {
        var levels = new[]
        {
            new StockOnHand("A", "Alpha", "A1", 6),
            new StockOnHand("B", "Bravo", "B1", 5),
            new StockOnHand("C", "Charlie", "C1", 0),
            new StockOnHand("D", "Delta", "D1", 2),
            new StockOnHand("E", "Echo", "E1", 2),
        };
        var low = LowStock.Items(levels);
        Assert.Equal(["D", "E", "B"], low.Select(level => level.ArticleId));
    }

    [Theory]
    [InlineData(UserRole.Cashier, true, false, false, false)]
    [InlineData(UserRole.Manager, false, true, true, true)]
    [InlineData(UserRole.Owner, false, true, true, true)]
    public void AccessFollowsTheRoleTable(UserRole role, bool own, bool profit, bool charts, bool export)
    {
        var access = DashboardAccess.For(role);
        Assert.Equal((own, profit, charts, export), (access.OwnFiguresOnly, access.ShowGrossProfit, access.ShowCharts, access.CanExport));
    }

    [Fact]
    public void ReportQuotesValuesThatNeedIt()
    {
        var csv = DashboardReport.ToCsv([("Top", "Shirt, red \"XL\"", DashboardReport.Number(12.5m))]);
        Assert.Equal("section,label,value" + Environment.NewLine + "Top,\"Shirt, red \"\"XL\"\"\",12.50" + Environment.NewLine, csv);
    }

    [Fact]
    public void FilterByTypesKeepsTheListedTypesCaseInsensitivelyAndAnEmptySetMeansNoFilter()
    {
        var lines = new[]
        {
            Sale("1", "2026-11-10", "A", 1, 10m, 4m, productType: "Jackets"),
            Sale("2", "2026-11-10", "B", 1, 10m, 4m, productType: "Jeans"),
            Sale("3", "2026-11-10", "C", 1, 10m, 4m, productType: "Belts"),
            Return("4", "2026-11-11", "A", 1, 10m, 4m, productType: "Jackets"),
        };
        Assert.Equal(["1", "4"], DashboardCalculator.FilterByTypes(lines, ["jackets"]).Select(line => line.Transaction));
        Assert.Equal(["2", "3"], DashboardCalculator.FilterByTypes(lines, ["Jeans", "BELTS"]).Select(line => line.Transaction)); // an "Other" group is a set
        Assert.Equal(4, DashboardCalculator.FilterByTypes(lines, []).Count);
        Assert.Empty(DashboardCalculator.FilterByTypes(lines, ["Hats"]));
    }

    [Fact]
    public void EveryFigureComesFromTheFilteredLinesIncludingThePreviousPeriod()
    {
        var lines = new[]
        {
            // One receipt with two types: it counts once for each type, but only its own lines' units and amounts.
            Sale("R1", "2026-11-10", "A", 2, 10m, 4m, brand: "Nike", productType: "Jackets"),
            Sale("R1", "2026-11-10", "B", 1, 30m, 10m, brand: "Levi's", productType: "Jeans"),
            Sale("R2", "2026-11-12", "B", 1, 30m, 10m, brand: "Levi's", productType: "Jeans"),
            // The previous period (the 18 days before the month) holds a jacket and three jeans.
            Sale("R0", "2026-10-20", "A", 1, 10m, 4m, brand: "Nike", productType: "Jackets"),
            Sale("R3", "2026-10-21", "B", 3, 30m, 10m, brand: "Levi's", productType: "Jeans"),
        };
        var jackets = DashboardCalculator.FilterByTypes(lines, ["Jackets"]);
        var now = DashboardCalculator.Totals(jackets, Month, Sixteen, TaxMode.Included);
        var before = DashboardCalculator.Totals(jackets, Month.Previous(), Sixteen, TaxMode.Included);
        Assert.Equal((1, 2), (now.Transactions, now.ItemsSold));
        Assert.Equal((1, 1), (before.Transactions, before.ItemsSold));
        Assert.True(now.GrossProfit > 0m);

        var all = DashboardCalculator.Totals(lines, Month, Sixteen, TaxMode.Included);
        Assert.Equal(2, all.Transactions);
        Assert.Equal(4, all.ItemsSold);
        Assert.True(now.Sales < all.Sales);

        var brands = DashboardCalculator.TopBrands(jackets, Month, Sixteen, TaxMode.Included);
        Assert.Equal(["Nike"], brands.Select(brand => brand.Brand));
        var series = DashboardCalculator.SalesOverTime(jackets, Month, SeriesGranularity.Daily, Sixteen, TaxMode.Included);
        Assert.Equal(now.Sales, series.Sum(point => point.Amount));
    }

    private static DashboardLine Line(string transaction, string stamp, string brand, string type, int units = 1) =>
        new(transaction, DateTime.Parse(stamp, Invariant), brand, type, "", units, 10m, 4m, false);

    private static readonly DashboardLine[] Mixed =
    [
        Line("1", "2026-11-10 09:30", "Nike", "Jackets"),
        Line("2", "2026-11-10 15:00", "Nike", "Jeans"),
        Line("3", "2026-11-10 15:20", "Levi's", "Jeans", 2),
        Line("4", "2026-11-11 10:00", "Nike", "Jackets"),
        Line("5", "2026-11-12 10:00", "Levi's", "Jackets"),
    ];

    private static TimeBucket Day(string day) => new(SeriesGranularity.Daily, DateTime.Parse(day, Invariant), DateTime.Parse(day, Invariant));

    [Fact]
    public void FiltersCombineAcrossDimensions()
    {
        var day = new DashboardFilter(Day("2026-11-10"));
        Assert.Equal(["1", "2", "3"], day.Apply(Mixed).Select(line => line.Transaction));
        var dayBrand = day with { Brand = "nike" };
        Assert.Equal(["1", "2"], dayBrand.Apply(Mixed).Select(line => line.Transaction));
        var all = dayBrand with { Types = ["Jeans"] };
        Assert.Equal(["2"], all.Apply(Mixed).Select(line => line.Transaction));
        Assert.Equal(["2", "3"], (day with { Types = ["Jeans"] }).Apply(Mixed).Select(line => line.Transaction));
        Assert.Equal(5, DashboardFilter.None.Apply(Mixed).Count);
        Assert.True(DashboardFilter.None.IsEmpty);
        Assert.False(all.IsEmpty);
    }

    [Fact]
    public void AVisualizationIsFilteredByTheOtherDimensionsOnly()
    {
        var all = new DashboardFilter(Day("2026-11-10"), "Nike", ["Jeans"]);
        // The trendline ignores the time pick: Nike jeans on every day.
        Assert.Equal(["2"], all.Without(FilterDimension.Time).Apply(Mixed).Select(line => line.Transaction));
        // The brands ignore the brand pick: jeans of that day, from every brand.
        Assert.Equal(["2", "3"], all.Without(FilterDimension.Brand).Apply(Mixed).Select(line => line.Transaction));
        // Whatever the types bar shows ignores the type pick: Nike lines of that day.
        Assert.Equal(["1", "2"], all.Without(FilterDimension.Type).Apply(Mixed).Select(line => line.Transaction));
        Assert.False(all.Without(FilterDimension.Time).Has(FilterDimension.Time));
        Assert.True(all.Without(FilterDimension.Time).Has(FilterDimension.Brand));
    }

    [Fact]
    public void BucketsKnowTheirRangeAndThePreviousOne()
    {
        var hour = new TimeBucket(SeriesGranularity.Hourly, new DateTime(2026, 11, 10, 15, 0, 0), new DateTime(2026, 11, 10, 15, 0, 0));
        Assert.Equal(new DateTime(2026, 11, 10, 16, 0, 0), hour.EndExclusive);
        Assert.Equal(new DateTime(2026, 11, 10, 14, 0, 0), hour.Previous().From);
        Assert.Equal(new DateOnly(2026, 11, 10), hour.Days.Start);
        var midnight = new TimeBucket(SeriesGranularity.Hourly, new DateTime(2026, 11, 10, 0, 0, 0), new DateTime(2026, 11, 10, 0, 0, 0));
        Assert.Equal(new DateOnly(2026, 11, 9), midnight.Previous().Days.Start); // the hour before midnight is yesterday's 23:00

        var day = Day("2026-11-10");
        Assert.Equal(new DateTime(2026, 11, 11), day.EndExclusive);
        Assert.Equal(new DateTime(2026, 11, 9), day.Previous().From);

        var week = new TimeBucket(SeriesGranularity.Weekly, new DateTime(2026, 11, 9), new DateTime(2026, 11, 15));
        Assert.Equal((new DateTime(2026, 11, 2), new DateTime(2026, 11, 8)), (week.Previous().From, week.Previous().To));
        Assert.Equal(new DateTime(2026, 11, 16), week.EndExclusive);
        Assert.Equal(7, week.Days.Days);
    }

    [Fact]
    public void SelectingABucketComparesWithThePreviousBucketAndTheOtherFiltersApplyToBothSides()
    {
        var lines = Mixed.Append(Line("0", "2026-11-09 11:00", "Nike", "Jeans", 3)).ToArray();
        var filter = new DashboardFilter(Day("2026-11-10"), "Nike", null);
        var now = DashboardCalculator.Totals(filter.Apply(lines), filter.Time!.Days, Sixteen, TaxMode.Included);
        var previousFilter = filter with { Time = filter.Time.Previous() };
        var before = DashboardCalculator.Totals(previousFilter.Apply(lines), previousFilter.Time!.Days, Sixteen, TaxMode.Included);
        Assert.Equal((2, 2), (now.Transactions, now.ItemsSold));
        Assert.Equal((1, 3), (before.Transactions, before.ItemsSold));
    }

    [Fact]
    public void ABucketIsAPointOfTheSeriesOnlyWithTheSameGranularityAndStart()
    {
        var points = DashboardCalculator.SalesOverTime(Mixed, new DatePeriod(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 12)), SeriesGranularity.Daily, Sixteen, TaxMode.Included);
        var bucket = TimeBucket.Of(SeriesGranularity.Daily, points[1]);
        Assert.Contains(points, point => bucket.IsPoint(SeriesGranularity.Daily, point));
        Assert.DoesNotContain(points, point => bucket.IsPoint(SeriesGranularity.Weekly, point));
        Assert.DoesNotContain(points.Where((_, i) => i != 1), point => bucket.IsPoint(SeriesGranularity.Daily, point));
    }

    private static List<DashboardLine> TypeLines(int count) =>
        [.. Enumerable.Range(1, count).Select(i => Sale("T" + i, "2026-11-10", "A", 1, i * 10m, 4m, productType: "Type" + i))];

    [Fact]
    public void SalesByTypeGroupCaseInsensitivelySortBiggestFirstAndIgnoreReturnsOtherPeriodsAndUntypedLines()
    {
        var lines = new[]
        {
            Sale("1", "2026-11-10", "A", 1, 10m, 4m, productType: "Jacket"),
            Sale("2", "2026-11-10", "A", 2, 10m, 4m, productType: "jacket"),
            Sale("3", "2026-11-11", "B", 1, 50m, 4m, productType: "Jeans"),
            Sale("4", "2026-11-11", "C", 1, 30m, 4m, productType: "Belt"),
            Sale("5", "2026-11-12", "D", 1, 99m, 4m, productType: ""), // no type: left out
            Sale("6", "2026-09-01", "E", 1, 99m, 4m, productType: "Hats"), // outside the period
            Return("7", "2026-11-13", "B", 1, 50m, 4m, productType: "Jeans"), // returns are not subtracted, as in the Sales figure
        };
        var types = DashboardCalculator.SalesByType(lines, Month, Sixteen, TaxMode.Included);
        Assert.Equal(["Jeans", "Belt", "Jacket"], types.Select(item => item.ProductType)); // Jeans 50, then Belt and Jacket 30 each: by name
        Assert.Equal([50m, 30m, 30m], types.Select(item => item.Amount));
        Assert.Equal([1, 1, 3], types.Select(item => item.Units)); // jackets sold: 1 + 2 units, returns not counted
        Assert.InRange(types.Sum(item => item.Share), 0.9999m, 1.0001m);
        Assert.Equal(110m, types.Sum(item => item.Amount));
    }

    [Fact]
    public void SalesByTypeEqualTheSalesFigureWhenEveryLineHasAType()
    {
        var lines = TypeLines(4).Append(Return("R", "2026-11-12", "A", 1, 10m, 4m, productType: "Type1")).ToList();
        var totals = DashboardCalculator.Totals(lines, Month, Sixteen, TaxMode.Included);
        var byType = DashboardCalculator.SalesByType(lines, Month, Sixteen, TaxMode.Included);
        Assert.Equal(totals.Sales, byType.Sum(item => item.Amount));
        Assert.Equal(totals.ItemsSold, byType.Sum(item => item.Units)); // the same sold-units rule as the Items sold figure (returns not subtracted)
        Assert.Empty(DashboardCalculator.SalesByType([], Month, Sixteen, TaxMode.Included));
        Assert.Empty(DashboardCalculator.SalesByType([Return("R", "2026-11-12", "A", 1, 10m, 4m)], Month, Sixteen, TaxMode.Included));
    }

    [Fact]
    public void SalesByTypeUseTheStoreTaxModeLikeTheSalesFigure()
    {
        var lines = new[] { Sale("1", "2026-11-10", "A", 1, 100m, 40m, productType: "Jackets") };
        var excluded = DashboardCalculator.SalesByType(lines, Month, Sixteen, TaxMode.Excluded);
        Assert.Equal(DashboardCalculator.Totals(lines, Month, Sixteen, TaxMode.Excluded).Sales, excluded[0].Amount);
        Assert.Equal(116m, excluded[0].Amount);
    }

    [Fact]
    public void FoldBeyondKeepsTheBiggestTenAndFoldsTheRestIntoOther()
    {
        var folded = TypeDistribution.FoldBeyond(DashboardCalculator.SalesByType(TypeLines(12), Month, Sixteen, TaxMode.Included));
        Assert.Equal(11, folded.Count);
        Assert.Equal(["Type12", "Type11", "Type10", "Type9", "Type8", "Type7", "Type6", "Type5", "Type4", "Type3", ""], folded.Select(item => item.ProductType));
        Assert.True(folded[10].IsOther);
        Assert.Equal(30m, folded[10].Amount); // Type2 (20) + Type1 (10)
        Assert.Equal(2, folded[10].Units);
        Assert.Equal(2, folded[10].Types);
        Assert.All(folded.Take(10), item => Assert.False(item.IsOther));
        Assert.InRange(folded.Sum(item => item.Share), 0.9999m, 1.0001m);
    }

    [Fact]
    public void FoldBeyondLeavesTenOrFewerTypesAloneAndANarrowerLimitFoldsTheRest()
    {
        var ten = DashboardCalculator.SalesByType(TypeLines(10), Month, Sixteen, TaxMode.Included);
        Assert.Equal(10, TypeDistribution.FoldBeyond(ten).Count);
        Assert.DoesNotContain(TypeDistribution.FoldBeyond(ten), item => item.IsOther);
        Assert.Equal(5, TypeDistribution.FoldBeyond(ten, 4).Count);
        Assert.Equal(6, TypeDistribution.FoldBeyond(ten, 4)[4].Types);
    }

    [Fact]
    public void AFoldedOtherEntryFiltersByEveryTypeItStandsFor()
    {
        var folded = TypeDistribution.FoldBeyond(DashboardCalculator.SalesByType(TypeLines(12), Month, Sixteen, TaxMode.Included));
        Assert.Equal("Type12", folded[0].Key);
        Assert.Equal(["Type12"], folded[0].Members);
        var other = folded[^1];
        Assert.Equal(TypeShare.OtherKey, other.Key);
        Assert.Equal(["Type2", "Type1"], other.Members);
    }
}
