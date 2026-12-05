namespace Estoq.Core.Backup;

/// <summary>
/// One day of the backup heat map: how many backups were made that day and how many of those also reached Google Drive.
/// <see cref="IsInRange"/> is false for the blank squares before the first day and after today.
/// </summary>
public readonly record struct HeatmapCell(DateOnly Date, int Count, int CloudCount, bool IsInRange)
{
    /// <summary>0 = no backup that day, 1 = only on this computer (offline, or not uploaded yet), 2 = at least one copy is on Google Drive.</summary>
    public int Kind => Count <= 0 ? 0 : CloudCount > 0 ? 2 : 1;
}

/// <summary>
/// The days a heat map of backups covers, laid out in weeks (columns) of seven days (rows) starting on the user's first day of the week, like the
/// contribution graph on GitHub. Pure and free of the UI so the layout can be tested.
/// </summary>
public sealed record BackupHeatmapGrid(IReadOnlyList<IReadOnlyList<HeatmapCell>> Weeks, int Days, int BackedUpDays)
{
    /// <summary>Every square, week after week, each week top to bottom (always <c>Weeks.Count * 7</c> of them).</summary>
    public IEnumerable<HeatmapCell> Cells => Weeks.SelectMany(week => week);
}

public static class BackupHeatmap
{
    /// <summary>How long the history of backup days is kept (a little over a year, so the full-year view is always complete).</summary>
    public const int HistoryDays = 400;

    public const int ShortRangeDays = 30;

    public const int YearRangeDays = 365;

    /// <param name="backupDays">One entry per backup made (the local calendar day of each); the same day may repeat.</param>
    /// <param name="cloudDays">The same, for the backups that reached Google Drive (a subset of <paramref name="backupDays"/>).</param>
    /// <param name="today">The local calendar day the range ends on.</param>
    /// <param name="days">How many days back to show, today included.</param>
    /// <param name="firstDay">The day each column starts on.</param>
    public static BackupHeatmapGrid Build(IEnumerable<DateOnly> backupDays, IEnumerable<DateOnly> cloudDays, DateOnly today, int days, DayOfWeek firstDay)
    {
        ArgumentNullException.ThrowIfNull(backupDays);
        ArgumentNullException.ThrowIfNull(cloudDays);
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);

        var counts = backupDays.GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        var cloudCounts = cloudDays.GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        var start = today.AddDays(1 - days);
        var gridStart = start.AddDays(-(((int)start.DayOfWeek - (int)firstDay + 7) % 7));

        var weeks = new List<IReadOnlyList<HeatmapCell>>();
        var backedUp = 0;
        for (var weekStart = gridStart; weekStart <= today; weekStart = weekStart.AddDays(7))
        {
            var week = new HeatmapCell[7];
            for (var i = 0; i < 7; i++)
            {
                var day = weekStart.AddDays(i);
                var inRange = day >= start && day <= today;
                var count = inRange && counts.TryGetValue(day, out var n) ? n : 0;
                if (count > 0)
                {
                    backedUp++;
                }

                var cloud = inRange && cloudCounts.TryGetValue(day, out var c) ? Math.Min(c, count) : 0;
                week[i] = new HeatmapCell(day, count, cloud, inRange);
            }

            weeks.Add(week);
        }

        return new BackupHeatmapGrid(weeks, days, backedUp);
    }
}
