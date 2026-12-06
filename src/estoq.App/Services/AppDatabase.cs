using Estoq.Infrastructure.Backup;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.Infrastructure.Security;
using Estoq.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>Where services get a database context. One short-lived context per operation; the connection is pooled.</summary>
public interface IAppDatabase
{
    EstoqDbContext Open();

    /// <summary>The database as the backup service uses it (online backup, staged restore).</summary>
    IBackupSource BackupSource { get; }

    /// <summary>Replaces the database key. Needs every other use of the database to be finished; throws <c>KeyRotationException</c> when it cannot.</summary>
    void RotateKey();
}

/// <summary>
/// The encrypted estoq database in <c>%ProgramData%\estoq\Data</c> (docs/technical/data-layer.md). The key is created on
/// first run and kept under DPAPI machine scope. Debug builds fill an empty database from the fixtures in <c>data/dummy_*.csv</c>
/// when they are found beside a git checkout; set ESTOQ_SEED=0 to start empty and see the setup wizard.
/// </summary>
public sealed class AppDatabase : IAppDatabase
{
    private readonly EstoqDatabase _database;

    private AppDatabase(EstoqDatabase database) => _database = database;

    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "estoq");

    public static DatabaseKeyStore KeyStore { get; } = new(DataFolder);

    public EstoqDbContext Open() => _database.CreateContext();

    public IBackupSource BackupSource => _database;

    public void RotateKey()
    {
        _database.RotateKey(KeyStore);

        // The rotation drops a staged database restore; pictures staged for it would match nothing.
        BackupBundle.DiscardStagedImages(ImagesFolder);
    }

    /// <summary>The product pictures folder (<c>%ProgramData%\estoq\ProductImages</c>).</summary>
    public static string ImagesFolder { get; } = Path.Combine(DataFolder, "ProductImages");

    public static AppDatabase Start()
    {
        var path = Path.Combine(DataFolder, "Data", "estoq.db");

        // A restore chosen in Settings > Data waits as a staged file; it is swapped in here, before the database is opened.
        // The staged pictures belong to the staged database: swapped in only once it was, or when no database is waiting (a swap that was cut short retries).
        var restored = EstoqDatabase.ApplyStagedRestore(path);
        if (restored || !File.Exists(EstoqDatabase.StagedRestorePath(path)))
        {
            BackupBundle.ApplyStagedImages(ImagesFolder);
        }

        var key = new DatabaseKeyStore(DataFolder).GetOrCreate();
        var database = EstoqDatabase.Open(path, key);
        var app = new AppDatabase(database);
#if DEBUG
        app.SeedFixturesWhenEmpty();
#endif
        return app;
    }

#if DEBUG
    private void SeedFixturesWhenEmpty()
    {
        if (Environment.GetEnvironmentVariable("ESTOQ_SEED") == "0")
        {
            return;
        }

        using var context = Open();
        if (context.Users.Any() || context.StoreSettings.Any())
        {
            return;
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var data = Path.Combine(directory.FullName, "data");
            if (File.Exists(Path.Combine(directory.FullName, ".git")) || Directory.Exists(Path.Combine(directory.FullName, ".git")))
            {
                if (File.Exists(Path.Combine(data, "dummy_staff.csv")))
                {
                    new DummyDataImporter(context, data).Import();
                }

                return;
            }
        }
    }
#endif

    /// <summary>The id of a currency row, created when the code is new.</summary>
    public static int CurrencyId(EstoqDbContext context, string code)
    {
        ArgumentNullException.ThrowIfNull(context);
        var key = code.Trim().ToUpperInvariant();
        var id = context.Currencies.Where(c => c.CurrencyCode == key).Select(c => (int?)c.CurrencyId).FirstOrDefault();
        if (id is not null)
        {
            return id.Value;
        }

        var currency = new Currency { CurrencyCode = key };
        context.Currencies.Add(currency);
        context.SaveChanges();
        return currency.CurrencyId;
    }

    /// <summary>A stored UTC time as local time for display.</summary>
    public static DateTime Local(DateTime stored) => DateTime.SpecifyKind(stored, DateTimeKind.Utc).ToLocalTime();

    /// <summary>The user id to store, or null when nobody is signed in (0).</summary>
    public static int? UserKey(int staffId) => staffId == 0 ? null : staffId;
}
