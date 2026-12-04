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

    private readonly Lock _rotation = new();
    private DbContextOptions<EstoqDbContext> _options;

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

    /// <summary>Whether the file opens and reads with <paramref name="key"/>. A wrong key and a damaged file look the same (SQLite error 26).</summary>
    public static bool CanOpen(string path, string key)
    {
        Initialise();
        try
        {
            using var connection = new SqliteConnection(ConnectionString(path, key, pooling: false));
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM sqlite_master";
            command.ExecuteScalar();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    private static DbContextOptions<EstoqDbContext> BuildOptions(string path, string key, bool pooling) =>
        new DbContextOptionsBuilder<EstoqDbContext>()
            .UseSqlite(ConnectionString(path, key, pooling))
            .AddInterceptors(new ConnectionPragmas())
            .Options;

    public static string ConnectionString(string path, string key, bool pooling = true) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Password = key,
            Pooling = pooling,
        }.ToString();

    /// <summary>
    /// Replaces the database key with a new random one (docs/technical/encryption.md). The caller must hold no open context, because
    /// rekeying needs the only connection and the rollback journal (it fails in WAL mode). The new key is staged first, checked by
    /// reading the file with it, and only then made current; a failure leaves the old key in force. Connections opened afterwards
    /// use the new key and switch back to WAL on their own.
    /// </summary>
    /// <exception cref="KeyRotationException">The database is in use, or the new key could not be verified.</exception>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void RotateKey(Security.DatabaseKeyStore keyStore)
    {
        ArgumentNullException.ThrowIfNull(keyStore);
        lock (_rotation)
        {
            var current = keyStore.Read();
            var next = Security.DatabaseKeyStore.NewKey();
            ReleaseConnections();
            keyStore.Stage(next);
            try
            {
                using (var connection = new SqliteConnection(ConnectionString(Path, current, pooling: false)))
                {
                    connection.Open();
                    Run(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
                    if (!string.Equals(Run(connection, "PRAGMA journal_mode=DELETE"), "delete", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new KeyRotationException("The database could not leave WAL mode; another connection is open.");
                    }

                    Run(connection, $"PRAGMA rekey = '{next}'");
                }
            }
            catch (SqliteException error)
            {
                keyStore.Discard();
                throw new KeyRotationException("The database is in use and could not be rekeyed.", error);
            }
            catch (KeyRotationException)
            {
                keyStore.Discard();
                throw;
            }

            if (!CanOpen(Path, next))
            {
                // Leave the staged key in place: Recover settles it at the next start (the database may carry either key).
                throw new KeyRotationException("The database did not open with the new key. Restart estoq to finish or undo the change.");
            }

            keyStore.Commit();
            _options = BuildOptions(Path, next, pooling: true);
        }
    }

    private static string? Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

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

/// <summary>A key rotation that did not complete. The message is plain text for the screen; the old key is still in force unless it says to restart.</summary>
public sealed class KeyRotationException : InvalidOperationException
{
    public KeyRotationException(string message) : base(message)
    {
    }

    public KeyRotationException(string message, Exception inner) : base(message, inner)
    {
    }
}
