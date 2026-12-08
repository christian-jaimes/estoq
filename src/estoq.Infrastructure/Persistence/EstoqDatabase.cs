using System.Data.Common;
using Estoq.Infrastructure.Backup;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Estoq.Infrastructure.Persistence;

/// <summary>
/// Opens the encrypted database: initialises the SQLite provider once, builds the connection string with the key,
/// applies the connection pragmas on every open and runs the migrations.
/// </summary>
public sealed class EstoqDatabase : IBackupSource
{
    private static readonly Lock InitLock = new();
    private static bool _initialised;

    private readonly Lock _rotation = new();
    private DbContextOptions<EstoqDbContext> _options;
    private string _key;

    private EstoqDatabase(string path, string key, DbContextOptions<EstoqDbContext> options)
    {
        Path = path;
        _key = key;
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
        // Switch to WAL on a read-write connection first. A rekey or restore leaves the file in rollback-journal mode, and EF's existence
        // check opens a read-only connection, where the WAL pragma fails with "attempt to write a readonly database".
        using (var connection = new SqliteConnection(ConnectionString(path, key, pooling: false)))
        {
            connection.Open();
            Run(connection, "PRAGMA journal_mode=WAL");
        }

        var database = new EstoqDatabase(path, key, options);
        using var context = database.CreateContext();
        context.Database.Migrate();
        BarcodeAssigner.Run(context);
        ProductImageNamer.Backfill(context);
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

            // A restore staged with the old key would not open with the new one, so it is dropped (the owner chooses it again).
            DeleteWithSidecars(StagedRestorePath(Path));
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
            _key = next;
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

    /// <summary>
    /// Writes a consistent copy of the live database to <paramref name="destinationPath"/>, encrypted with <paramref name="destinationKey"/> instead of the
    /// database key (docs/features/backup.md). Uses SQLite's online backup API, never a file copy, so it is safe while the app writes (WAL).
    /// The copy is first made with the database key (the proven path), then rekeyed. An existing file at the destination is replaced.
    /// </summary>
    public void BackupTo(string destinationPath, string destinationKey, IProgress<double>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentException.ThrowIfNullOrEmpty(destinationKey);
        lock (_rotation)
        {
            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(destinationPath));
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            DeleteWithSidecars(destinationPath);
            using (var source = new SqliteConnection(ConnectionString(Path, _key, pooling: false)))
            using (var copy = new SqliteConnection(ConnectionString(destinationPath, _key, pooling: false)))
            {
                source.Open();
                copy.Open();

                // Progress: copying the pages is the first half; re-encrypting the copy with the backup key (the rekey cannot say how far it is) is the
                // second half, so the bar creeps through it instead of standing still at the end of the copy.
                CopyPages(source, copy, progress is null ? null : fraction => progress.Report(fraction * 0.5));
            }

            var seconds = Math.Max(3d, new FileInfo(destinationPath).Length / 40_000_000d);
            SlowStep.Run(() => { Rekey(destinationPath, _key, destinationKey); return true; }, 0.5, 0.97, seconds, fraction => progress?.Report(fraction));
            progress?.Report(1);
        }
    }

    /// <summary>
    /// Prepares a restore: checks the backup opens with <paramref name="backupKey"/> and is complete, then writes it next to the database re-encrypted
    /// with the database key as <see cref="StagedRestoreName"/>. Nothing live changes; <see cref="ApplyStagedRestore"/> swaps it in at the next start.
    /// </summary>
    /// <exception cref="BackupException">The file cannot be opened with the key, is damaged, or was made by a newer estoq.</exception>
    public void StageRestore(string backupPath, string backupKey, IProgress<RestoreProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        lock (_rotation)
        {
            var staged = StagedRestorePath(Path);
            var temporary = staged + ".tmp";
            DeleteWithSidecars(temporary);
            var size = new FileInfo(backupPath).Length;
            var expectedSeconds = Math.Max(2d, size / 60_000_000d);

            void Report(RestoreStage stage, double fraction) => progress?.Report(new RestoreProgress(stage, fraction));

            try
            {
                // Copy (0 to 10 %), integrity check (10 to 50 %), rekey to this computer's key (50 to 95 %), open test (to 100 %). Only the copy can
                // be interrupted part-way; the check and the rekey run to the end of their step, and cancelling is honoured between steps.
                Report(RestoreStage.Checking, 0);
                CopyFile(backupPath, temporary, size, fraction => Report(RestoreStage.Checking, fraction * 0.1), cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                var check = SlowStep.Run(() => BackupVerifier.Check(temporary, backupKey), 0.1, 0.5, expectedSeconds, fraction => Report(RestoreStage.Checking, fraction));
                if (check != BackupCheck.Ok)
                {
                    throw new BackupException(check);
                }

                cancellationToken.ThrowIfCancellationRequested();
                SlowStep.Run(() => { Rekey(temporary, backupKey, _key); return true; }, 0.5, 0.95, expectedSeconds, fraction => Report(RestoreStage.Securing, fraction));
                if (!CanOpen(temporary, _key))
                {
                    throw new BackupException(BackupCheck.CannotOpen);
                }

                cancellationToken.ThrowIfCancellationRequested();
                DeleteWithSidecars(staged);
                File.Move(temporary, staged);
                Report(RestoreStage.Securing, 1);
            }
            finally
            {
                DeleteWithSidecars(temporary);
            }
        }
    }

    /// <summary>Removes a staged restore that was not started or was cancelled. The live database is never touched.</summary>
    public void DiscardStagedRestore()
    {
        lock (_rotation)
        {
            DeleteWithSidecars(StagedRestorePath(Path));
        }
    }

    private static void CopyFile(string source, string destination, long size, Action<double> progress, CancellationToken cancellationToken)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        var buffer = new byte[1 << 20];
        long done = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
            done += read;
            progress(size == 0 ? 1 : (double)done / size);
        }
    }

    /// <summary>The file a staged restore waits in, beside the database.</summary>
    public const string StagedRestoreName = "estoq.db.restore";

    public static string StagedRestorePath(string databasePath) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(databasePath))!, StagedRestoreName);

    /// <summary>
    /// Swaps a staged restore in. Call it at start-up before the database is opened. The replaced database is kept as <c>estoq.db.before-restore</c>.
    /// Returns true when a restore was applied.
    /// </summary>
    public static bool ApplyStagedRestore(string databasePath)
    {
        var staged = StagedRestorePath(databasePath);
        if (!File.Exists(staged))
        {
            return false;
        }

        var previous = databasePath + ".before-restore";
        ReleaseConnections();
        try
        {
            if (File.Exists(databasePath))
            {
                File.Move(databasePath, previous, overwrite: true);
            }

            File.Delete(databasePath + "-wal");
            File.Delete(databasePath + "-shm");
            File.Move(staged, databasePath);
            return true;
        }
        catch (IOException)
        {
            // Put the old database back and leave the staged file for the next start.
            if (!File.Exists(databasePath) && File.Exists(previous))
            {
                File.Move(previous, databasePath);
            }

            return false;
        }
    }

    // SQLite's online backup in steps of 256 pages, so progress can be reported (the same API as SqliteConnection.BackupDatabase, which gives none).
    private static void CopyPages(SqliteConnection source, SqliteConnection destination, Action<double>? report)
    {
        var backup = SQLitePCL.raw.sqlite3_backup_init(destination.Handle, "main", source.Handle, "main");
        if (backup is null || backup.IsInvalid)
        {
            throw new BackupException("The backup could not be started.");
        }

        try
        {
            var best = 0d;
            int result;
            do
            {
                result = SQLitePCL.raw.sqlite3_backup_step(backup, 256);
                var total = SQLitePCL.raw.sqlite3_backup_pagecount(backup);
                if (total > 0)
                {
                    // A write by the app restarts the copy from the first page; progress never goes backwards.
                    best = Math.Max(best, (total - SQLitePCL.raw.sqlite3_backup_remaining(backup)) / (double)total);
                    report?.Invoke(best);
                }

                if (result is SQLitePCL.raw.SQLITE_BUSY or SQLitePCL.raw.SQLITE_LOCKED)
                {
                    Thread.Sleep(50);
                }
            }
            while (result is SQLitePCL.raw.SQLITE_OK or SQLitePCL.raw.SQLITE_BUSY or SQLitePCL.raw.SQLITE_LOCKED);

            if (result != SQLitePCL.raw.SQLITE_DONE)
            {
                throw new BackupException("The backup could not be completed.");
            }
        }
        finally
        {
            _ = SQLitePCL.raw.sqlite3_backup_finish(backup);
        }
    }

    private static void Rekey(string path, string currentKey, string newKey)
    {
        using var connection = new SqliteConnection(ConnectionString(path, currentKey, pooling: false));
        connection.Open();
        Run(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
        Run(connection, "PRAGMA journal_mode=DELETE");
        Run(connection, $"PRAGMA rekey = '{newKey}'");
    }

    private static void DeleteWithSidecars(string path)
    {
        File.Delete(path);
        File.Delete(path + "-wal");
        File.Delete(path + "-shm");
    }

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
