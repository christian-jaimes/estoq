namespace Estoq.Core.Dashboard;

/// <summary>
/// The units in stock of one product type and its share of all units on hand (0 to 1). <paramref name="IsOther"/> marks the folded "other types" entry,
/// and <paramref name="Types"/> is how many product types it stands for (1 for a type of its own).
/// </summary>
public sealed record TypeShare(string ProductType, int Units, decimal Share, bool IsOther = false, int Types = 1)
{
    /// <summary>The key of the "other" entry, which has no type of its own.</summary>
    public const string OtherKey = "*other*";

    /// <summary>Identifies the entry: its product type, or <see cref="OtherKey"/> for the folded one.</summary>
    public string Key => IsOther ? OtherKey : ProductType;

    /// <summary>The product types the entry stands for: itself, or every type folded into "other". Filtering by an entry means filtering by these.</summary>
    public IReadOnlyList<string> Members { get; init; } = [ProductType];
}

/// <summary>How the units on hand are spread over product types, for the stock distribution bar of the dashboard.</summary>
public static class StockDistribution
{
    /// <summary>Units per product type, the biggest first (then by name). Articles with no type or no stock are left out; no stock at all gives an empty list.</summary>
    public static IReadOnlyList<TypeShare> ByType(IEnumerable<StockOnHand> levels)
    {
        var groups = levels.Where(level => level.OnHand > 0 && level.ProductType.Length > 0)
            .GroupBy(level => level.ProductType, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Type: group.First().ProductType, Units: group.Sum(level => level.OnHand)))
            .OrderByDescending(item => item.Units).ThenBy(item => item.Type, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var total = groups.Sum(item => item.Units);
        return [.. groups.Select(item => new TypeShare(item.Type, item.Units, (decimal)item.Units / total))];
    }

    /// <summary>The most product types shown on their own; everything beyond is folded into "other".</summary>
    public const int TopTypes = 10;

    /// <summary>Keeps the <paramref name="top"/> biggest types and folds every other one into a single "other" entry (named by the caller, which localizes it). Up to <paramref name="top"/> types there is no "other".</summary>
    public static IReadOnlyList<TypeShare> FoldBeyond(IReadOnlyList<TypeShare> shares, int top = TopTypes)
    {
        if (shares.Count <= top)
        {
            return shares;
        }

        var rest = shares.Skip(top).ToList();
        return [.. shares.Take(top), new TypeShare(string.Empty, rest.Sum(item => item.Units), rest.Sum(item => item.Share), true, rest.Count) { Members = [.. rest.Select(item => item.ProductType)] }];
    }
}
