using Estoq.Core.Backup;
using Xunit;

namespace Estoq.Core.Tests;

public class BackupHeatmapTests
{
    private static readonly DateOnly Today = new(2026, 12, 5); // a Saturday

    [Fact]
    public void WeeksAreSevenDaysAndStartOnTheChosenDay()
    {
        var grid = BackupHeatmap.Build([], [], Today, 30, DayOfWeek.Monday);

        Assert.All(grid.Weeks, week => Assert.Equal(7, week.Count));
        Assert.All(grid.Weeks, week => Assert.Equal(DayOfWeek.Monday, week[0].Date.DayOfWeek));
        Assert.Equal(Today, grid.Weeks[^1][5].Date);
    }

    [Fact]
    public void OnlyTheDaysInTheRangeCount()
    {
        var grid = BackupHeatmap.Build([], [], Today, 30, DayOfWeek.Sunday);

        Assert.Equal(30, grid.Cells.Count(c => c.IsInRange));
        Assert.True(grid.Cells.Last().IsInRange); // Sunday-first weeks end on Saturday, which is today
    }

    [Fact]
    public void ADayIsOnDriveOnlyWhenACopyReachedIt()
    {
        var yesterday = Today.AddDays(-1);
        var grid = BackupHeatmap.Build([Today, Today, yesterday, Today.AddDays(-40)], [Today], Today, 30, DayOfWeek.Monday);

        Assert.Equal(2, grid.BackedUpDays);
        var cells = grid.Cells.ToDictionary(c => c.Date);
        Assert.Equal(2, cells[Today].Kind);
        Assert.Equal(2, cells[Today].Count);
        Assert.Equal(1, cells[yesterday].Kind);
        Assert.Equal(0, cells[Today.AddDays(-2)].Kind);
    }

    [Fact]
    public void AYearIsAboutFiftyThreeWeeks()
    {
        var grid = BackupHeatmap.Build([], [], Today, BackupHeatmap.YearRangeDays, DayOfWeek.Monday);

        Assert.InRange(grid.Weeks.Count, 52, 53);
        Assert.Equal(365, grid.Cells.Count(c => c.IsInRange));
    }
}
