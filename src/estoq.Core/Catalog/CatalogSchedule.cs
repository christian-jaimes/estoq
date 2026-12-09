namespace Estoq.Core.Catalog;

/// <summary>How often the catalog updates by itself. <see cref="Manual"/> means only when the owner presses Update now (or changes the catalog settings).</summary>
public enum CatalogSchedule
{
    Daily,
    Weekly,
    Monthly,
    Manual,
}

/// <summary>When the catalog is due. Pure rules, no clock.</summary>
public static class CatalogScheduleRules
{
    public static CatalogSchedule Default => CatalogSchedule.Daily;

    /// <summary>The time between automatic updates; null for <see cref="CatalogSchedule.Manual"/>.</summary>
    public static TimeSpan? Interval(CatalogSchedule schedule) => schedule switch
    {
        CatalogSchedule.Daily => TimeSpan.FromDays(1),
        CatalogSchedule.Weekly => TimeSpan.FromDays(7),
        CatalogSchedule.Monthly => TimeSpan.FromDays(30),
        CatalogSchedule.Manual => null,
        _ => throw new ArgumentOutOfRangeException(nameof(schedule)),
    };

    /// <summary>
    /// True when an automatic update should run now: never made yet, a problem is waiting to be retried, or the last update is at least one interval old.
    /// A manual catalog is never due; it still builds when first turned on, because turning it on runs it directly.
    /// </summary>
    public static bool IsDue(DateTime? lastUpdateUtc, bool hasProblem, CatalogSchedule schedule, DateTime nowUtc)
    {
        if (Interval(schedule) is not { } interval)
        {
            return false;
        }

        return hasProblem || lastUpdateUtc is null || nowUtc - lastUpdateUtc.Value >= interval;
    }
}
