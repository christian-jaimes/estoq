using System.Text.RegularExpressions;
using Estoq.Core.Products;

namespace Estoq.Core.MasterData;

/// <summary>Validation and small calculations of master data, without a database (docs/features/master-data.md).</summary>
public static partial class MasterDataRules
{
    public const int MaxNameLength = 60;
    public const int MaxCodeLength = 5;

    /// <summary>The price tiers a brand can have, from the top of the market to the bottom. Stored as these English values, shown translated (<c>MasterData_Tier_*</c>).</summary>
    public static readonly IReadOnlyList<string> PriceTiers =
        ["Luxury", "Accessible Luxury", "Premium", "Contemporary", "Mid-Market", "High Street", "Fast Fashion", "Budget"];

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexPattern();

    /// <summary>Upper-case "#RRGGBB" for a valid colour (with or without the "#"), or null when the text is not a colour.</summary>
    public static string? NormalizeHex(string? text)
    {
        var value = ProductNaming.Clean(text);
        if (value.Length == 0)
        {
            return null;
        }

        if (!value.StartsWith('#'))
        {
            value = "#" + value;
        }

        return HexPattern().IsMatch(value) ? value.ToUpperInvariant() : null;
    }

    /// <summary>
    /// True when saving <paramref name="draftName"/> over <paramref name="originalName"/> changes the stored name (extra spaces do not count).
    /// A rename shows on every product that uses the record, so the pop-up asks for confirmation first (docs/features/master-data.md).
    /// </summary>
    public static bool IsRename(string? originalName, string? draftName) =>
        !string.Equals(ProductNaming.Clean(originalName), ProductNaming.Clean(draftName), StringComparison.Ordinal);

    /// <summary>Checks everything that needs no database. Returns <see cref="MasterError.None"/> when the draft may be saved.</summary>
    public static MasterError Validate(MasterDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var name = ProductNaming.Clean(draft.Name);
        if (name.Length == 0)
        {
            return MasterError.NameRequired;
        }

        if (name.Length > MaxNameLength)
        {
            return MasterError.NameTooLong;
        }

        if (MasterFields.ParentRequired(draft.Kind) && draft.ParentId is null)
        {
            return MasterError.ParentRequired;
        }

        var fields = MasterFields.For(draft.Kind);
        var texts = new[] { draft.Text1, draft.Text2, draft.Text3, draft.Text4 };
        for (var i = 0; i < fields.Count; i++)
        {
            switch (fields[i])
            {
                case MasterField.Hex when NormalizeHex(texts[i]) is null:
                    return MasterError.HexInvalid;
                case MasterField.Website when !IsWebsite(texts[i]):
                    return MasterError.WebsiteInvalid;
            }
        }

        return MasterError.None;
    }

    /// <summary>An empty website is fine; otherwise it needs a dot and no spaces ("example.com", "https://example.com").</summary>
    public static bool IsWebsite(string? text)
    {
        var value = ProductNaming.Clean(text);
        return value.Length == 0 || (!value.Contains(' ', StringComparison.Ordinal) && value.Contains('.', StringComparison.Ordinal) && value.Length <= 200);
    }

    /// <summary>
    /// A code of up to <see cref="MaxCodeLength"/> upper-case letters and digits built from a name, not in <paramref name="existing"/>. Codes are never typed: they come from here.
    /// Several words give their initials (up to five), one word its first three letters. When that is taken the code grows with more letters of the name
    /// ("NIK", then "NIKE"), and when the letters run out a number is added ("NIK2").
    /// </summary>
    public static string GenerateCode(string name, IEnumerable<string?> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var used = existing.Where(code => !string.IsNullOrEmpty(code)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var words = ProductNaming.Clean(name).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var letters = new string([.. ProductNaming.Key(name).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
        var baseCode = words.Length > 1
            ? new string([.. words.Select(word => ProductNaming.Key(word)).Where(word => word.Length > 0).Take(MaxCodeLength).Select(word => char.ToUpperInvariant(word[0]))])
            : letters[..Math.Min(3, letters.Length)];
        if (baseCode.Length == 0)
        {
            baseCode = "GEN";
        }

        var candidates = new List<string> { baseCode };
        for (var length = baseCode.Length + 1; length <= Math.Min(MaxCodeLength, letters.Length); length++)
        {
            candidates.Add(letters[..length]);
        }

        foreach (var candidate in candidates)
        {
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }

        for (var suffix = 2; ; suffix++)
        {
            var digits = suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var candidate = baseCode[..Math.Min(baseCode.Length, MaxCodeLength - digits.Length)] + digits;
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>A URL-friendly slug: lower case, accents removed, words joined by "-".</summary>
    public static string Slugify(string name)
    {
        var key = ProductNaming.Key(name).ToLowerInvariant();
        var builder = new System.Text.StringBuilder(key.Length);
        foreach (var c in key)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(c);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        return builder.ToString().Trim('-');
    }

    /// <summary>The order of <paramref name="ids"/> after moving <paramref name="id"/> one place up (<paramref name="direction"/> -1) or down (+1); unchanged at either end or when the id is not listed.</summary>
    public static IReadOnlyList<int> Move(IReadOnlyList<int> ids, int id, int direction)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var list = ids.ToList();
        var index = list.IndexOf(id);
        var target = index + Math.Sign(direction);
        if (index < 0 || target < 0 || target >= list.Count || direction == 0)
        {
            return list;
        }

        (list[index], list[target]) = (list[target], list[index]);
        return list;
    }
}
