using System.Globalization;
using Estoq.Core.Roles;

namespace Estoq.Core.Sales;

/// <summary>
/// One discount percentage the till offers: whether it is active and which roles may use it. Managers and owners manage the list in
/// Settings > Discounts.
/// </summary>
public sealed record DiscountOption(decimal Percent, bool IsActive, bool Cashier, bool Manager, bool Owner)
{
    /// <summary>True when the discount is active and switched on for <paramref name="role"/>.</summary>
    public bool IsOfferedTo(UserRole role) => IsActive && IsOn(role);

    /// <summary>The on/off switch of one role, whether or not the discount is active.</summary>
    public bool IsOn(UserRole role) => role switch
    {
        UserRole.Cashier => Cashier,
        UserRole.Manager => Manager,
        _ => Owner,
    };

    public DiscountOption WithRole(UserRole role, bool on) => role switch
    {
        UserRole.Cashier => this with { Cashier = on },
        UserRole.Manager => this with { Manager = on },
        _ => this with { Owner = on },
    };
}

/// <summary>Why a discount list change was refused.</summary>
public enum DiscountListError
{
    None,

    /// <summary>Not a percentage above 0 up to 100 with at most two decimals.</summary>
    InvalidPercent,

    /// <summary>That percentage is already in the list.</summary>
    Duplicate,

    /// <summary>The percentage is not in the list.</summary>
    NotFound,
}

/// <summary>
/// The store's discount list (docs/features/settings.md, Discounts), read by the point of sale each time it opens. The point of sale
/// offers a role only the active percentages switched on for it. The list is immutable; every change returns a new list, kept sorted.
/// </summary>
public sealed record DiscountSettings(IReadOnlyList<DiscountOption> Options)
{
    /// <summary>Starting list: 5 to 30 % in steps of 5, all active; cashiers up to 10 %, managers and owners all of them.</summary>
    public static DiscountSettings Default { get; } = new(
    [
        new DiscountOption(5m, true, true, true, true),
        new DiscountOption(10m, true, true, true, true),
        new DiscountOption(15m, true, false, true, true),
        new DiscountOption(20m, true, false, true, true),
        new DiscountOption(25m, true, false, true, true),
        new DiscountOption(30m, true, false, true, true),
    ]);

    /// <summary>The active percentages switched on for <paramref name="role"/>, lowest first.</summary>
    public IReadOnlyList<decimal> PercentsFor(UserRole role) =>
        Options.Where(option => option.IsOfferedTo(role)).Select(option => option.Percent).OrderBy(percent => percent).ToList();

    /// <summary>Adds a percentage, active, on for every role.</summary>
    public DiscountListError Add(decimal percent, out DiscountSettings result)
    {
        result = this;
        if (!IsValidOption(percent))
        {
            return DiscountListError.InvalidPercent;
        }

        if (Options.Any(option => option.Percent == percent))
        {
            return DiscountListError.Duplicate;
        }

        result = new DiscountSettings(Options.Append(new DiscountOption(percent, true, true, true, true))
            .OrderBy(option => option.Percent).ToList());
        return DiscountListError.None;
    }

    public DiscountListError Remove(decimal percent, out DiscountSettings result)
    {
        result = this;
        if (Options.All(option => option.Percent != percent))
        {
            return DiscountListError.NotFound;
        }

        result = new DiscountSettings(Options.Where(option => option.Percent != percent).ToList());
        return DiscountListError.None;
    }

    public DiscountListError SetActive(decimal percent, bool isActive, out DiscountSettings result) =>
        Change(percent, option => option with { IsActive = isActive }, out result);

    public DiscountListError SetRole(decimal percent, UserRole role, bool on, out DiscountSettings result) =>
        Change(percent, option => option.WithRole(role, on), out result);

    /// <summary>A discount percentage: above 0 up to 100, at most two decimals.</summary>
    public static bool IsValidOption(decimal percent) => percent > 0m && DiscountPolicy.IsValidPercent(percent);

    /// <summary>The list as audit fields (see <see cref="Estoq.Core.Settings.SettingsDiff"/>): one entry per percentage, "Listed" or "Removed" and its switches.</summary>
    public IReadOnlyDictionary<string, string> ToFields()
    {
        var fields = new Dictionary<string, string>();
        foreach (var option in Options)
        {
            var key = "Discount " + option.Percent.ToString("0.##", CultureInfo.InvariantCulture) + " %";
            fields[key] = $"{(option.IsActive ? "Active" : "Inactive")}; cashier {(option.Cashier ? "on" : "off")}, manager {(option.Manager ? "on" : "off")}, owner {(option.Owner ? "on" : "off")}";
        }

        return fields;
    }

    private DiscountListError Change(decimal percent, Func<DiscountOption, DiscountOption> change, out DiscountSettings result)
    {
        result = this;
        if (Options.All(option => option.Percent != percent))
        {
            return DiscountListError.NotFound;
        }

        result = new DiscountSettings(Options.Select(option => option.Percent == percent ? change(option) : option).ToList());
        return DiscountListError.None;
    }
}
