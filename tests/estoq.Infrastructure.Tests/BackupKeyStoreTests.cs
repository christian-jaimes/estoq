using System.Security.Cryptography;
using Estoq.Core.Backup;
using Estoq.Infrastructure.Backup;
using Xunit;

namespace Estoq.Infrastructure.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class BackupKeyStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "estoq-backupkeys-" + Guid.NewGuid().ToString("N")[..10]);

    private BackupKeyStore Store() => new(_folder, DataProtectionScope.CurrentUser);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked temp file is not a test failure.
        }
    }

    [Fact]
    public void NothingExistsUntilARecoveryKeyIsEstablished() => Assert.False(Store().Exists);

    [Fact]
    public void EstablishStoresTheDerivedKeyNotTheRecoveryKey()
    {
        var recovery = RecoveryKey.Generate();
        var store = Store();
        store.Establish(recovery);

        Assert.True(store.Exists);
        Assert.Equal(RecoveryKey.DeriveBackupKey(recovery, store.ReadSalt()), store.ReadKey());
        foreach (var file in Directory.GetFiles(_folder))
        {
            Assert.DoesNotContain(RecoveryKey.Normalize(recovery), System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(file)), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void SameSaltUsesTheStoredKeyAndAnotherSaltNeedsTheRecoveryKey()
    {
        var recovery = RecoveryKey.Generate();
        var store = Store();
        store.Establish(recovery);

        Assert.Equal(store.ReadKey(), store.KeyFor(store.ReadSalt(), recoveryKey: null));

        var otherSalt = RecoveryKey.NewSalt();
        Assert.Throws<BackupException>(() => store.KeyFor(otherSalt, recoveryKey: null));
        Assert.Equal(RecoveryKey.DeriveBackupKey(recovery, otherSalt), store.KeyFor(otherSalt, recovery));
    }

    [Fact]
    public void AdoptMakesThisComputerUseTheOtherRecoveryKey()
    {
        var store = Store();
        store.Establish(RecoveryKey.Generate());
        var oldKey = RecoveryKey.Generate();
        var salt = RecoveryKey.NewSalt();
        store.Adopt(oldKey, salt);

        Assert.Equal(salt, store.ReadSalt());
        Assert.Equal(RecoveryKey.DeriveBackupKey(oldKey, salt), store.ReadKey());
    }

    [Fact]
    public void DriveSignInIsKeptProtectedAndCanBeForgotten()
    {
        var tokens = new DriveTokenStore(_folder, DataProtectionScope.CurrentUser);
        Assert.Null(tokens.Load());

        tokens.Save("refresh-token-value", "owner@example.test");
        Assert.True(tokens.Exists);
        Assert.DoesNotContain("refresh-token-value", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_folder, DriveTokenStore.FileName))), StringComparison.Ordinal);
        var loaded = tokens.Load();
        Assert.Equal("refresh-token-value", loaded?.RefreshToken);
        Assert.Equal("owner@example.test", loaded?.Email);

        tokens.Delete();
        Assert.False(tokens.Exists);
    }

    [Fact]
    public void OAuthConfigComesFromAFileWhenTheEnvironmentIsEmpty()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, GoogleOAuthConfig.FileName), "{ \"clientId\": \"id-1\", \"clientSecret\": \"s-1\" }");
        var config = GoogleOAuthConfig.Load([_folder]);
        if (Environment.GetEnvironmentVariable("ESTOQ_GOOGLE_CLIENT_ID") is null)
        {
            Assert.Equal("id-1", config.ClientId);
            Assert.Equal("s-1", config.ClientSecret);
        }

        Assert.False(GoogleOAuthConfig.Load([Path.Combine(_folder, "missing")]).IsConfigured && Environment.GetEnvironmentVariable("ESTOQ_GOOGLE_CLIENT_ID") is null);
    }
}
