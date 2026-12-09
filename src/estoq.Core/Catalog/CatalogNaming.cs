using System.Security.Cryptography;
using System.Text;

namespace Estoq.Core.Catalog;

/// <summary>Names for the catalog's folders and files, and the fingerprints that tell whether a file changed. Pure.</summary>
public static class CatalogNaming
{
    public const int MaxNameLength = 100;

    /// <summary>A name every file system accepts: invalid characters dropped, spaces collapsed, no trailing dot, capped in length; <paramref name="fallback"/> when nothing is left.</summary>
    public static string SafeName(string? name, string fallback)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var text = new string([.. (name ?? string.Empty).Where(c => !invalid.Contains(c) && !char.IsControl(c) && c is not ('<' or '>' or ':' or '"' or '|' or '?' or '*'))]);
        text = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        if (text.Length > MaxNameLength)
        {
            text = text[..MaxNameLength].TrimEnd('.', ' ');
        }

        return text.Length == 0 ? fallback : text;
    }

    /// <summary>
    /// Makes names unique among siblings, keeping the order given: the second "Boots" becomes "Boots (2)". Comparison ignores case, like Windows.
    /// </summary>
    public static IReadOnlyList<string> MakeUnique(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(names.Count);
        foreach (var name in names)
        {
            var candidate = name;
            for (var n = 2; !used.Add(candidate); n++)
            {
                candidate = $"{name} ({n})";
            }

            result.Add(candidate);
        }

        return result;
    }

    /// <summary>A short hash of the parts, in order. Equal parts give an equal fingerprint; a missing part differs from an empty one.</summary>
    public static string Fingerprint(params string?[] parts)
    {
        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            builder.Append(part is null ? "\u0001" : part.Replace("\u0000", string.Empty, StringComparison.Ordinal)).Append('\u0000');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..24].ToLowerInvariant();
    }
}
