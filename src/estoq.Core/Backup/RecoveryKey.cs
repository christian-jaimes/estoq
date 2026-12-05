using System.Security.Cryptography;
using System.Text;

namespace Estoq.Core.Backup;

/// <summary>
/// The recovery key shown once to the owner (24 characters in six groups) and the backup key derived from it. The recovery key is never
/// stored; the derived key is what encrypts every backup, so a backup opens on a new computer when the owner types the recovery key.
/// </summary>
public static class RecoveryKey
{
    // No 0, 1, I, O: easy to read from paper.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int Groups = 6;
    private const int GroupLength = 4;
    private const int SaltLength = 16;
    private const int KeyBytes = 32;

    /// <summary>The PBKDF2 work factor. Slow on purpose, so guessing a recovery key is expensive.</summary>
    public const int Iterations = 600_000;

    public static string Generate()
    {
        var key = new StringBuilder();
        for (var group = 0; group < Groups; group++)
        {
            if (group > 0)
            {
                key.Append('-');
            }

            for (var i = 0; i < GroupLength; i++)
            {
                key.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
            }
        }

        return key.ToString();
    }

    /// <summary>Upper case with dashes and spaces removed, so a key typed with or without separators is the same key.</summary>
    public static string Normalize(string? text) =>
        string.Concat((text ?? string.Empty).Where(c => c is not ('-' or ' ')).Select(char.ToUpperInvariant));

    public static bool IsValid(string? text)
    {
        var normalized = Normalize(text);
        return normalized.Length == Groups * GroupLength && normalized.All(c => Alphabet.Contains(c, StringComparison.Ordinal));
    }

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltLength);

    /// <summary>The 256-bit backup key (64 hex characters) for a recovery key and salt. The same input always gives the same key.</summary>
    public static string DeriveBackupKey(string recoveryKey, byte[] salt)
    {
        ArgumentNullException.ThrowIfNull(salt);
        if (!IsValid(recoveryKey))
        {
            throw new ArgumentException("Not a valid recovery key.", nameof(recoveryKey));
        }

        var bytes = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Normalize(recoveryKey)), salt, Iterations, HashAlgorithmName.SHA256, KeyBytes);
        try
        {
            return Convert.ToHexString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
