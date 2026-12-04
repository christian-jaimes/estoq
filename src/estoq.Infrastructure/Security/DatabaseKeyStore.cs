using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Estoq.Infrastructure.Security;

/// <summary>
/// Creates and reads the 256-bit database key. The key file holds the key protected with Windows DPAPI
/// (docs/technical/encryption.md). Machine scope by default so every Windows account on the PC opens the same
/// database. The key is returned as hex text for the connection string and is never logged.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DatabaseKeyStore(string directory, DataProtectionScope scope = DataProtectionScope.LocalMachine)
{
    public const string FileName = "database.key";

    private string KeyPath => Path.Combine(directory, FileName);

    public bool Exists => File.Exists(KeyPath);

    /// <summary>Returns the stored key, creating and storing a random one first when none exists.</summary>
    public string GetOrCreate()
    {
        if (Exists)
        {
            return Read();
        }

        Directory.CreateDirectory(directory);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var protectedKey = ProtectedData.Protect(key, null, scope);
            var temporary = KeyPath + ".tmp";
            File.WriteAllBytes(temporary, protectedKey);
            File.Move(temporary, KeyPath, overwrite: true);
            return Convert.ToHexString(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Reads the stored key. Throws when the file is missing or was protected by another machine.</summary>
    public string Read()
    {
        var key = ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), null, scope);
        try
        {
            return Convert.ToHexString(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
