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
        string brand = "Acme", string seller = "") =>
        new(transaction, DateTime.Parse(day + " 10:00", Invariant), brand, seller, units, price, cost, false);

    private static DashboardLine Return(string transaction, string day, string article, int units, decimal price, decimal cost) =>
        new(transaction, DateTime.Parse(day + " 12:00", Invariant), "Acme", "", units, price, cost, true);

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

    private static StockOnHand Stock(string id, string type, int onHand) => new(id, "Name " + id, "SKU-" + id, onHand, type);

    [Fact]
    public void StockByTypeGroupsCaseInsensitivelySortsBiggestFirstAndSharesAddUp()
    {
        var levels = new[]
        {
            Stock("1", "Jacket", 10), Stock("2", "jacket", 20), Stock("3", "Jeans", 50), Stock("4", "Belt", 20),
            Stock("5", "Cap", 0), // no stock: left out
            Stock("6", "", 9), // no type: left out
        };
        var types = StockDistribution.ByType(levels);
        Assert.Equal(["Jeans", "Jacket", "Belt"], types.Select(item => item.ProductType));
        Assert.Equal([50, 30, 20], types.Select(item => item.Units));
        Assert.Equal(1m, types.Sum(item => item.Share));
        Assert.Equal(0.5m, types[0].Share);
    }

    [Fact]
    public void StockByTypeIsEmptyWithoutStockAndBreaksTiesByName()
    {
        Assert.Empty(StockDistribution.ByType([]));
        Assert.Empty(StockDistribution.ByType([Stock("1", "Jeans", 0)]));
        var tie = StockDistribution.ByType([Stock("1", "Zip", 5), Stock("2", "Apron", 5)]);
        Assert.Equal(["Apron", "Zip"], tie.Select(item => item.ProductType));
    }

    [Fact]
    public void FoldBeyondKeepsTheBiggestTenAndFoldsTheRestIntoOther()
    {
        var levels = Enumerable.Range(1, 12).Select(i => Stock("T" + i, "Type" + i, i * 10)).ToList();
        var folded = StockDistribution.FoldBeyond(StockDistribution.ByType(levels));
        Assert.Equal(11, folded.Count);
        Assert.Equal(["Type12", "Type11", "Type10", "Type9", "Type8", "Type7", "Type6", "Type5", "Type4", "Type3", ""], folded.Select(item => item.ProductType));
        Assert.True(folded[10].IsOther);
        Assert.Equal(30, folded[10].Units); // Type2 (20) + Type1 (10)
        Assert.Equal(2, folded[10].Types);
        Assert.All(folded.Take(10), item => Assert.False(item.IsOther));
        Assert.InRange(folded.Sum(item => item.Share), 0.9999m, 1.0001m); // decimal division leaves a rounding crumb
    }

    [Fact]
    public void FoldBeyondLeavesTenOrFewerTypesAlone()
    {
        var ten = StockDistribution.ByType(Enumerable.Range(1, 10).Select(i => Stock("T" + i, "Type" + i, i)).ToList());
        Assert.Equal(10, StockDistribution.FoldBeyond(ten).Count);
        Assert.DoesNotContain(StockDistribution.FoldBeyond(ten), item => item.IsOther);
        Assert.Equal(5, StockDistribution.FoldBeyond(ten, 4).Count); // a smaller limit folds the other six
        Assert.Equal(6, StockDistribution.FoldBeyond(ten, 4)[4].Types);
    }
}
