using System.Globalization;
using Estoq.Core.Sales;

namespace Estoq.Core.Movements;

/// <summary>What the Movements filter bar asks for. Null or empty means "no restriction"; the multi-select filters match any ticked value.</summary>
public sealed record MovementFilter(
    DateRange? Dates = null,
    string? Text = null,
    IReadOnlyCollection<MovementKind>? Kinds = null,
    IReadOnlyCollection<string>? StaffNames = null);

/// <summary>The columns the movements table can be sorted by.</summary>
public enum MovementSort
{
    Date,
    Type,
    Product,
    Quantity,
    Reference,
    Staff,
}

/// <summary>The KPI cards: how many movements, units that came in, units that went out, and the net change of stock.</summary>
public readonly record struct MovementSummary(int Movements, int UnitsIn, int UnitsOut, int Net)
{
    public static MovementSummary Of(IEnumerable<MovementRecord> movements)
    {
        var count = 0;
        var received = 0;
        var removed = 0;
        foreach (var movement in movements)
        {
            count++;
            if (movement.Quantity > 0)
            {
                received += movement.Quantity;
            }
            else
            {
                removed -= movement.Quantity;
            }
        }

        return new MovementSummary(count, received, removed, received - removed);
    }
}

/// <summary>Filtering, sorting and paging helpers for the movements list.</summary>
public static class MovementsHistory
{
    /// <summary>The movements the filter matches, newest first.</summary>
    public static IReadOnlyList<MovementRecord> Apply(IEnumerable<MovementRecord> movements, MovementFilter filter)
    {
        var text = filter.Text?.Trim();
        return movements
            .Where(movement => filter.Dates is not { } dates || dates.Contains(DateOnly.FromDateTime(movement.At)))
            .Where(movement => filter.Kinds is not { Count: > 0 } kinds || kinds.Contains(movement.Kind))
            .Where(movement => filter.StaffNames is not { Count: > 0 } staff
                || staff.Contains(movement.Staff, StringComparer.OrdinalIgnoreCase))
            .Where(movement => string.IsNullOrEmpty(text) || Matches(movement, text))
            .OrderByDescending(movement => movement.At)
            .ThenByDescending(movement => movement.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Whether the text is part of the movement's id, product, SKU, size, colour, receipt, description or staff name.</summary>
    public static bool Matches(MovementRecord movement, string text) =>
        Has(movement.Id, text) || Has(movement.ProductName, text) || Has(movement.Sku, text) || Has(movement.Size, text)
        || Has(movement.Colour, text) || Has(movement.ReceiptNumber, text) || Has(movement.Description, text) || Has(movement.Staff, text);

    private static bool Has(string? value, string text) =>
        value is not null && value.Contains(text, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// Orders a list the filter already produced. Ties fall back to newest first, so the order never jumps between equal rows.
    /// <paramref name="kindName"/> gives the words of a type (they sort by what the user reads); without it the type code is used.
    /// </summary>
    public static IReadOnlyList<MovementRecord> Sort(
        IEnumerable<MovementRecord> movements,
        MovementSort sort,
        bool descending,
        Func<MovementKind, string>? kindName = null)
    {
        var comparer = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
        var name = kindName ?? MovementKinds.Code;
        IOrderedEnumerable<MovementRecord> ordered = sort switch
        {
            MovementSort.Type => Order(movements, movement => name(movement.Kind), comparer, descending),
            MovementSort.Product => Order(movements, movement => movement.ProductName, comparer, descending),
            MovementSort.Quantity => Order(movements, movement => movement.Quantity, Comparer<int>.Default, descending),
            MovementSort.Reference => Order(movements, movement => movement.ReceiptNumber, comparer, descending),
            MovementSort.Staff => Order(movements, movement => movement.Staff, comparer, descending),
            _ => descending ? movements.OrderByDescending(movement => movement.At) : movements.OrderBy(movement => movement.At),
        };

        return ordered
            .ThenByDescending(movement => movement.At)
            .ThenByDescending(movement => movement.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static IOrderedEnumerable<MovementRecord> Order<TKey>(
        IEnumerable<MovementRecord> movements,
        Func<MovementRecord, TKey> key,
        IComparer<TKey> comparer,
        bool descending) =>
        descending ? movements.OrderByDescending(key, comparer) : movements.OrderBy(key, comparer);

    /// <summary>
    /// How many rows to show once the row at <paramref name="index"/> must be listed (lazy loading in batches), so a deep link can reveal it.
    /// Returns <paramref name="shown"/> unchanged when it is already inside.
    /// </summary>
    public static int RowsToReveal(int index, int shown, int batchSize) =>
        index < shown ? shown : ((index / batchSize) + 1) * batchSize;
}
