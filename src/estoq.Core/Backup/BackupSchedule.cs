namespace Estoq.Core.Backup;

/// <summary>How often the automatic backup runs (docs/features/backup.md).</summary>
public enum BackupSchedule
{
    Daily,
    Weekly,
    Monthly,
}

/// <summary>When a backup is due, when the last one is too old, and how many copies are kept. Pure rules, no clock and no file system.</summary>
public static class BackupRules
{
    /// <summary>The "Not active" choice of a destination: no backups are made for it (this computer or Google Drive).</summary>
    public const int NotActive = 0;

    /// <summary>What the owner can pick for how many backups stay on this computer (the default is <see cref="LocalRetention"/>), or <see cref="NotActive"/>.</summary>
    public static IReadOnlyList<int> LocalChoices { get; } = [NotActive, 3, 5, 7, 14, 30];

    /// <summary>What the owner can pick for how many backups stay on Google Drive, or <see cref="NotActive"/>.</summary>
    public static IReadOnlyList<int> CloudChoices { get; } = [NotActive, 7, 14, 30, 60, 90, 180, 365];

    /// <summary>The nearest allowed value, so a hand-edited or old setting is always one of the choices.</summary>
    public static int Nearest(IReadOnlyList<int> choices, int value)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return choices.OrderBy(c => Math.Abs(c - value)).First();
    }

    /// <summary>Backups kept on Google Drive by default; older ones are deleted after a successful upload.</summary>
    public const int CloudRetention = 30;

    /// <summary>Backups kept in the local folder by default.</summary>
    public const int LocalRetention = 7;

    public static BackupSchedule Default => BackupSchedule.Daily;

    public static TimeSpan Interval(BackupSchedule schedule) => schedule switch
    {
        BackupSchedule.Daily => TimeSpan.FromDays(1),
        BackupSchedule.Weekly => TimeSpan.FromDays(7),
        BackupSchedule.Monthly => TimeSpan.FromDays(30),
        _ => throw new ArgumentOutOfRangeException(nameof(schedule)),
    };

    /// <summary>True when no backup has succeeded yet, or the last one is at least one interval old.</summary>
    public static bool IsDue(DateTime? lastSuccessUtc, BackupSchedule schedule, DateTime nowUtc) =>
        lastSuccessUtc is null || nowUtc - lastSuccessUtc.Value >= Interval(schedule);

    /// <summary>
    /// True when the last backup is more than twice the schedule's interval old, which raises the "backup is old" notification.
    /// A store that never backed up is not stale until the first interval has passed since <paramref name="enabledUtc"/>.
    /// </summary>
    public static bool IsStale(DateTime? lastSuccessUtc, DateTime enabledUtc, BackupSchedule schedule, DateTime nowUtc)
    {
        var since = lastSuccessUtc ?? enabledUtc;
        return nowUtc - since > Interval(schedule) * 2;
    }

    /// <summary>Whole days since the last backup, for the notification text.</summary>
    public static int DaysSince(DateTime? lastSuccessUtc, DateTime enabledUtc, DateTime nowUtc) =>
        Math.Max(0, (int)(nowUtc - (lastSuccessUtc ?? enabledUtc)).TotalDays);

    /// <summary>The items to delete so that only the newest <paramref name="keep"/> remain.</summary>
    public static IReadOnlyList<T> Excess<T>(IEnumerable<T> items, int keep, Func<T, DateTime> createdUtc)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(createdUtc);
        ArgumentOutOfRangeException.ThrowIfNegative(keep);
        return [.. items.OrderByDescending(createdUtc).Skip(keep)];
    }
}
