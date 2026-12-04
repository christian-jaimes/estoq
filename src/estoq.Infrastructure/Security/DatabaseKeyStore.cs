using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Estoq.Infrastructure.Security;

/// <summary>
/// Creates and reads the 256-bit database key. The key file holds the key protected with Windows DPAPI
/// (docs/technical/encryption.md). Machine scope by default so every Windows account on the PC opens the same
/// database. The key is returned as hex text for the connection string and is never logged.
/// A key rotation first stages the new key beside the current one (<see cref="NextFileName"/>), so a crash between
/// rekeying the database and replacing the key file never locks the data away (<see cref="Recover"/>).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DatabaseKeyStore(string directory, DataProtectionScope scope = DataProtectionScope.LocalMachine)
{
    public const string FileName = "database.key";

    /// <summary>The staged key of a rotation in progress.</summary>
    public const string NextFileName = "database.key.next";

    private string KeyPath => Path.Combine(directory, FileName);

    private string NextPath => Path.Combine(directory, NextFileName);

    public bool Exists => File.Exists(KeyPath);

    /// <summary>True while a rotation has staged a key that is not committed yet.</summary>
    public bool HasStagedKey => File.Exists(NextPath);

    /// <summary>Returns the stored key, creating and storing a random one first when none exists.</summary>
    public string GetOrCreate()
    {
        if (Exists)
        {
            TryRestrictExisting();
            return Read();
        }

        Directory.CreateDirectory(directory);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            Write(KeyPath, key);
            return Convert.ToHexString(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Reads the stored key. Throws when the file is missing or was protected by another machine.</summary>
    public string Read() => ReadFile(KeyPath);

    /// <summary>Applies the file permissions to a key file made before they existed. Best effort: another account may own the file.</summary>
    private void TryRestrictExisting()
    {
        try
        {
            Restrict(KeyPath);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            // Left as it is; the next account with rights over the file fixes it.
        }
    }

    /// <summary>A fresh random key as hex text, not stored anywhere.</summary>
    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Stores <paramref name="hexKey"/> as the next key. The current key stays the one in use until <see cref="Commit"/>.</summary>
    public void Stage(string hexKey)
    {
        var key = Convert.FromHexString(hexKey);
        try
        {
            Write(NextPath, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Makes the staged key the current one.</summary>
    public void Commit()
    {
        if (!HasStagedKey)
        {
            throw new InvalidOperationException("No staged key to commit.");
        }

        File.Move(NextPath, KeyPath, overwrite: true);
        Restrict(KeyPath);
    }

    /// <summary>Drops a staged key (the rotation failed before the database changed).</summary>
    public void Discard()
    {
        if (HasStagedKey)
        {
            File.Delete(NextPath);
        }
    }

    /// <summary>
    /// Settles an interrupted rotation. <paramref name="opens"/> tells whether the database opens with a key. When only the staged
    /// key opens it, it becomes the current key; otherwise the staged key is dropped. Returns the key to use.
    /// </summary>
    public string Recover(Func<string, bool> opens)
    {
        ArgumentNullException.ThrowIfNull(opens);
        var current = GetOrCreate();
        if (!HasStagedKey)
        {
            return current;
        }

        if (opens(current))
        {
            Discard();
            return current;
        }

        var staged = ReadFile(NextPath);
        if (opens(staged))
        {
            Commit();
            return staged;
        }

        return current;
    }

    private string ReadFile(string path)
    {
        var key = ProtectedData.Unprotect(File.ReadAllBytes(path), null, scope);
        try
        {
            return Convert.ToHexString(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private void Write(string path, byte[] key)
    {
        var protectedKey = ProtectedData.Protect(key, null, scope);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, protectedKey);
        Restrict(temporary);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// Only administrators and the system change or replace the key file; other accounts on the PC can read it, because every
    /// Windows account must be able to open the database (decision 4). Inherited rules are removed.
    /// </summary>
    public static void Restrict(string path)
    {
        var info = new FileInfo(path);
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Read, AccessControlType.Allow));
        // The account that created the file keeps control of it, so it can still be replaced on the next rotation.
        security.AddAccessRule(new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
        info.SetAccessControl(security);
    }
}
