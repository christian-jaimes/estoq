using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using Estoq.Infrastructure.Security;

namespace Estoq.Infrastructure.Backup;

/// <summary>The Google sign-in kept on this computer: a refresh token and the account's email, protected by Windows DPAPI (<c>google.token</c>). Never logged.</summary>
[SupportedOSPlatform("windows")]
public sealed class DriveTokenStore(string directory, DataProtectionScope scope = DataProtectionScope.LocalMachine)
{
    public const string FileName = "google.token";

    private sealed record Stored(string RefreshToken, string? Email, bool Catalog = false);

    private string TokenPath => Path.Combine(directory, FileName);

    public bool Exists => File.Exists(TokenPath);

    public void Save(string refreshToken, string? email, bool catalogGranted = false)
    {
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.SerializeToUtf8Bytes(new Stored(refreshToken, email, catalogGranted));
        try
        {
            var temporary = TokenPath + ".tmp";
            File.WriteAllBytes(temporary, ProtectedData.Protect(json, null, scope));
            DatabaseKeyStore.Restrict(temporary);
            File.Move(temporary, TokenPath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    /// <summary>True when the owner approved the catalog permission (<c>drive.file</c>) at sign-in.</summary>
    public bool CatalogGranted => Read()?.Catalog == true;

    /// <summary>The stored sign-in, or null when none exists or it cannot be read.</summary>
    public (string RefreshToken, string? Email)? Load() => Read() is { } stored ? (stored.RefreshToken, stored.Email) : null;

    private Stored? Read()
    {
        if (!Exists)
        {
            return null;
        }

        try
        {
            var json = ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), null, scope);
            try
            {
                var stored = JsonSerializer.Deserialize<Stored>(json);
                return stored is null || stored.RefreshToken.Length == 0 ? null : stored;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(json);
            }
        }
        catch (Exception error) when (error is CryptographicException or JsonException or IOException)
        {
            return null;
        }
    }

    public void Delete()
    {
        if (Exists)
        {
            File.Delete(TokenPath);
        }
    }
}
