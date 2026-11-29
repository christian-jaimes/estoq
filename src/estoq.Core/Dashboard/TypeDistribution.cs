namespace Estoq.Core.Dashboard;

/// <summary>
/// The sales of one product type (the amount and the units sold) and its share of all sales (0 to 1). <paramref name="IsOther"/> marks the folded "other types" entry, and
/// <paramref name="Types"/> is how many product types it stands for (1 for a type of its own).
/// </summary>
public sealed record TypeShare(string ProductType, decimal Amount, int Units, decimal Share, bool IsOther = false, int Types = 1)
{
    /// <summary>The key of the "other" entry, which has no type of its own.</summary>
    public const string OtherKey = "*other*";

    /// <summary>Identifies the entry: its product type, or <see cref="OtherKey"/> for the folded one.</summary>
    public string Key => IsOther ? OtherKey : ProductType;

    /// <summary>The product types the entry stands for: itself, or every type folded into "other". Filtering by an entry means filtering by these.</summary>
    public IReadOnlyList<string> Members { get; init; } = [ProductType];
}

/// <summary>Keeps the product types of the dashboard's types bar to a readable number.</summary>
public static class TypeDistribution
{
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
        return [.. shares.Take(top), new TypeShare(string.Empty, rest.Sum(item => item.Amount), rest.Sum(item => item.Units), rest.Sum(item => item.Share), true, rest.Count) { Members = [.. rest.Select(item => item.ProductType)] }];
    }
}
