using System.Runtime.Versioning;
using System.Security.Cryptography;
using Estoq.Core.Backup;
using Estoq.Infrastructure.Security;

namespace Estoq.Infrastructure.Backup;

/// <summary>The key that encrypts backups, as the backup service needs it (a fake stands in for tests).</summary>
public interface IBackupKeyStore
{
    bool Exists { get; }

    string ReadKey();

    byte[] ReadSalt();

    /// <summary>Derives and stores the backup key for a new recovery key (new random salt).</summary>
    void Establish(string recoveryKey);

    /// <summary>The key a backup with <paramref name="salt"/> opens with: the stored one when the salt matches, otherwise derived from <paramref name="recoveryKey"/>.</summary>
    /// <exception cref="BackupException">The salt differs from this computer's and no valid recovery key was given.</exception>
    string KeyFor(byte[] salt, string? recoveryKey);

    /// <summary>Stores the key for an existing recovery key and salt, so this computer keeps making backups that the same recovery key opens (after a restore).</summary>
    void Adopt(string recoveryKey, byte[] salt);
}

/// <summary>
/// The key that encrypts every backup (docs/technical/encryption.md). It is derived from the recovery key and a random salt; only the derived key
/// is kept on this computer, protected by Windows DPAPI (<c>backup.key</c>), and the salt beside it (<c>backup.salt</c>, not secret). The recovery key
/// itself is never stored. A backup opens on a new computer when the owner types the recovery key, which rebuilds the same key from the salt.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class BackupKeyStore(string directory, DataProtectionScope scope = DataProtectionScope.LocalMachine) : IBackupKeyStore
{
    public const string KeyFileName = "backup.key";
    public const string SaltFileName = "backup.salt";

    private string KeyPath => Path.Combine(directory, KeyFileName);

    private string SaltPath => Path.Combine(directory, SaltFileName);

    /// <summary>True once a recovery key has been set up on this computer.</summary>
    public bool Exists => File.Exists(KeyPath) && File.Exists(SaltPath);

    public void Establish(string recoveryKey) => Store(recoveryKey, RecoveryKey.NewSalt());

    public void Adopt(string recoveryKey, byte[] salt) => Store(recoveryKey, salt);

    public string ReadKey()
    {
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), null, scope);
        try
        {
            return Convert.ToHexString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public byte[] ReadSalt() => File.ReadAllBytes(SaltPath);

    public string KeyFor(byte[] salt, string? recoveryKey)
    {
        ArgumentNullException.ThrowIfNull(salt);
        if (Exists && salt.AsSpan().SequenceEqual(ReadSalt()))
        {
            return ReadKey();
        }

        if (!RecoveryKey.IsValid(recoveryKey))
        {
            throw new BackupException(BackupCheck.CannotOpen);
        }

        return RecoveryKey.DeriveBackupKey(recoveryKey!, salt);
    }

    private void Store(string recoveryKey, byte[] salt)
    {
        var key = Convert.FromHexString(RecoveryKey.DeriveBackupKey(recoveryKey, salt));
        try
        {
            Directory.CreateDirectory(directory);
            WriteAtomically(SaltPath, salt);
            WriteAtomically(KeyPath, ProtectedData.Protect(key, null, scope));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static void WriteAtomically(string path, byte[] content)
    {
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, content);
        DatabaseKeyStore.Restrict(temporary);
        File.Move(temporary, path, overwrite: true);
    }
}
