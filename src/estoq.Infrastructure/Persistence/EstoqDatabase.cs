using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Estoq.Infrastructure.Persistence;

/// <summary>
/// Opens the encrypted database: initialises the SQLite provider once, builds the connection string with the key,
/// applies the connection pragmas on every open and runs the migrations.
/// </summary>
public sealed class EstoqDatabase
{
    private static readonly Lock InitLock = new();
    private static bool _initialised;

    private readonly DbContextOptions<EstoqDbContext> _options;

    private EstoqDatabase(string path, DbContextOptions<EstoqDbContext> options)
    {
        Path = path;
        _options = options;
    }

    public string Path { get; }

    /// <param name="path">Database file. Created with its folder when missing.</param>
    /// <param name="key">Hex key from <see cref="Security.DatabaseKeyStore"/>. Never logged.</param>
    /// <param name="pooling">Keep connections open between operations (the app). Tests turn it off to release the file.</param>
    public static EstoqDatabase Open(string path, string key, bool pooling = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrEmpty(key);
        Initialise();

        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var options = new DbContextOptionsBuilder<EstoqDbContext>()
            .UseSqlite(ConnectionString(path, key, pooling))
            .AddInterceptors(new ConnectionPragmas())
            .Options;
        var database = new EstoqDatabase(path, options);
        using var context = database.CreateContext();
        context.Database.Migrate();
        return database;
    }

    public static string ConnectionString(string path, string key, bool pooling = true) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Password = key,
            Pooling = pooling,
        }.ToString();

    public EstoqDbContext CreateContext() => new(_options);

    /// <summary>Releases pooled connections so the file can be copied, backed up or deleted.</summary>
    public static void ReleaseConnections() => SqliteConnection.ClearAllPools();

    private static void Initialise()
    {
        lock (InitLock)
        {
            if (_initialised)
            {
                return;
            }

            SQLitePCL.Batteries_V2.Init();
            _initialised = true;
        }
    }

    /// <summary>Foreign keys, WAL, synchronous NORMAL and a busy timeout on every connection (docs/technical/data-model.md).</summary>
    private sealed class ConnectionPragmas : DbConnectionInterceptor
    {
        private const string Pragmas =
            "PRAGMA foreign_keys=ON; PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=5000;";

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            using var command = connection.CreateCommand();
            command.CommandText = Pragmas;
            command.ExecuteNonQuery();
        }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = Pragmas;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
