using System.Globalization;

namespace Estoq.Core.Backup;

/// <summary>The name of a backup file: <c>estoq-backup-20261205-103000.estoqbak</c> (UTC), sortable and free of private data.</summary>
public static class BackupFileName
{
    public const string Extension = ".estoqbak";

    private const string Prefix = "estoq-backup-";
    private const string Format = "yyyyMMdd-HHmmss";

    public static string Create(DateTime utc) =>
        Prefix + utc.ToString(Format, CultureInfo.InvariantCulture) + Extension;

    /// <summary>The time in a backup file name, or false when the name is not one of ours.</summary>
    public static bool TryParse(string name, out DateTime utc)
    {
        utc = default;
        if (name is null || !name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(Extension, StringComparison.Ordinal))
        {
            return false;
        }

        var stamp = name[Prefix.Length..^Extension.Length];
        if (!DateTime.TryParseExact(stamp, Format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc))
        {
            return false;
        }

        return true;
    }
}
