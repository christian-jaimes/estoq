using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.Infrastructure.Security;
using Xunit;

namespace Estoq.Infrastructure.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class KeyRotationTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "estoq-keys-" + Guid.NewGuid().ToString("N")[..10]);

    private string DbPath => Path.Combine(_folder, "Data", "estoq.db");

    private DatabaseKeyStore Store() => new(_folder, DataProtectionScope.CurrentUser);

    public void Dispose()
    {
        EstoqDatabase.ReleaseConnections();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked temp file is not a test failure.
        }
    }

    private (EstoqDatabase Database, string Key) OpenWithData()
    {
        var key = Store().GetOrCreate();
        var database = EstoqDatabase.Open(DbPath, key, pooling: false);
        using var context = database.CreateContext();
        context.Brands.Add(new Brand { BrandName = "Kept" });
        context.SaveChanges();
        return (database, key);
    }

    [Fact]
    public void Rotation_changes_the_key_and_keeps_the_data()
    {
        var (database, oldKey) = OpenWithData();
        var store = Store();

        database.RotateKey(store);

        var newKey = store.Read();
        Assert.NotEqual(oldKey, newKey);
        Assert.False(store.HasStagedKey);
        Assert.False(EstoqDatabase.CanOpen(DbPath, oldKey));
        Assert.True(EstoqDatabase.CanOpen(DbPath, newKey));

        // The same instance now uses the new key, and the data is still there.
        using var context = database.CreateContext();
        Assert.Equal("Kept", context.Brands.Single().BrandName);
        context.Brands.Add(new Brand { BrandName = "After" });
        context.SaveChanges();
        Assert.Equal(2, context.Brands.Count());
    }

    [Fact]
    public void Rotation_can_run_twice()
    {
        var (database, _) = OpenWithData();
        var store = Store();
        database.RotateKey(store);
        var first = store.Read();
        database.RotateKey(store);
        Assert.NotEqual(first, store.Read());
        using var context = database.CreateContext();
        Assert.Equal("Kept", context.Brands.Single().BrandName);
    }

    [Fact]
    public void Recover_promotes_the_staged_key_only_when_the_database_carries_it()
    {
        var (_, oldKey) = OpenWithData();
        var store = Store();
        var next = DatabaseKeyStore.NewKey();

        // Staged but the database never changed: the current key stays.
        store.Stage(next);
        Assert.Equal(oldKey, store.Recover(key => EstoqDatabase.CanOpen(DbPath, key)));
        Assert.False(store.HasStagedKey);

        // The database was rekeyed but the key file was not replaced: the staged key wins.
        store.Stage(next);
        EstoqDatabase.ReleaseConnections();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(EstoqDatabase.ConnectionString(DbPath, oldKey, pooling: false)))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode=DELETE;";
            command.ExecuteNonQuery();
            command.CommandText = $"PRAGMA rekey = '{next}'";
            command.ExecuteNonQuery();
        }

        Assert.Equal(next, store.Recover(key => EstoqDatabase.CanOpen(DbPath, key)));
        Assert.Equal(next, store.Read());
        Assert.False(store.HasStagedKey);
    }

    [Fact]
    public void Key_file_is_writable_only_by_administrators_system_and_its_creator()
    {
        var store = Store();
        store.GetOrCreate();
        var path = Path.Combine(_folder, DatabaseKeyStore.FileName);

        var rules = new FileInfo(path).GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var userRule = Assert.Single(rules, r => r.IdentityReference == users);
        Assert.True(userRule.FileSystemRights.HasFlag(FileSystemRights.ReadData));
        Assert.Equal((FileSystemRights)0, userRule.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership));
        Assert.Equal(AccessControlType.Allow, userRule.AccessControlType);
        Assert.DoesNotContain(rules, r => r.IdentityReference == new SecurityIdentifier(WellKnownSidType.WorldSid, null));
        Assert.True(new FileInfo(path).GetAccessControl().AreAccessRulesProtected);
    }
}
