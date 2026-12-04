using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Persistence;

/// <summary>Where the next page starts: the last row the caller already has. Ties on the time are broken by id.</summary>
public readonly record struct PageCursor(DateTime At, long Id);

/// <summary>One page of rows. <see cref="Next"/> is the cursor of the last row (for keyset paging by date); <see cref="HasMore"/> says another page follows.</summary>
public sealed record PageResult<T>(IReadOnlyList<T> Rows, bool HasMore, PageCursor? Next)
{
    public PageResult<TOut> Map<TOut>(Func<IReadOnlyList<T>, IReadOnlyList<TOut>> map) => new(map(Rows), HasMore, Next);
}

/// <summary>Helpers the sales and movements queries share: date bounds, text search and paging.</summary>
internal static class QueryParts
{
    public const string LikeEscape = "\\";

    /// <summary>The stored (UTC) bounds of a range of local days: first instant of the first day up to, not including, the day after the last.</summary>
    public static (DateTime From, DateTime Until) Bounds(Estoq.Core.Sales.DateRange range) =>
        (LocalStart(range.From), LocalStart(range.To.AddDays(1)));

    private static DateTime LocalStart(DateOnly day) =>
        DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local).ToUniversalTime();

    /// <summary>A LIKE pattern for "contains this text" (the escape character is <see cref="LikeEscape"/>). SQLite's LIKE ignores case for ASCII.</summary>
    public static string Contains(string text) =>
        "%" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";

    /// <summary>Reads one page plus one row, so <c>HasMore</c> is known without a count.</summary>
    public static PageResult<T> Read<T>(IQueryable<T> ordered, int skip, int size, Func<T, PageCursor> cursorOf)
    {
        var rows = ordered.Skip(skip).Take(size + 1).ToList();
        var hasMore = rows.Count > size;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return new PageResult<T>(rows, hasMore, rows.Count == 0 ? null : cursorOf(rows[^1]));
    }
}
