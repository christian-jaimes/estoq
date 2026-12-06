using Estoq.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Backup;

/// <summary>What checking a backup file found.</summary>
public enum BackupCheck
{
    Ok,

    /// <summary>The file does not open with the key. A wrong key and a damaged file look the same to SQLite (error 26).</summary>
    CannotOpen,

    /// <summary>The file opens but its integrity check failed.</summary>
    Damaged,

    /// <summary>The file was made by a newer estoq (it holds migrations this version does not know).</summary>
    NewerVersion,
}

/// <summary>A backup or restore that could not be completed. <see cref="Reason"/> says why, for a localized message.</summary>
public sealed class BackupException : InvalidOperationException
{
    public BackupException(BackupCheck reason) : base($"Backup check failed: {reason}") => Reason = reason;

    public BackupException(string message) : base(message) => Reason = BackupCheck.CannotOpen;

    public BackupException(string message, Exception inner) : base(message, inner) => Reason = BackupCheck.CannotOpen;

    public BackupCheck Reason { get; }
}

/// <summary>Checks that a backup file opens with its key, is intact and belongs to this version of estoq.</summary>
public static class BackupVerifier
{
    /// <param name="checkVersion">
    /// False when checking a copy of this computer's own live database (a backup): it can carry migrations from a newer build that was run on this data
    /// (for example another branch), and that must not stop it being backed up. True for a restore, which must refuse a backup this build cannot read.
    /// </param>
    public static BackupCheck Check(string path, string key, bool checkVersion = true)
    {
        if (!BackupBundle.IsBundle(path))
        {
            return CheckDatabase(path, key, checkVersion);
        }

        // A bundle (database and pictures): the database part is checked as a file of its own, then the pictures must decrypt end to end.
        BackupBundle.Header? header;
        try
        {
            header = BackupBundle.ReadHeader(path);
        }
        catch (IOException)
        {
            return BackupCheck.Damaged;
        }

        if (header is null)
        {
            return BackupCheck.Damaged;
        }

        if (header.Version > BackupBundle.FormatVersion)
        {
            return BackupCheck.NewerVersion;
        }

        var extracted = path + ".check.tmp";
        try
        {
            BackupBundle.ExtractDatabase(path, extracted);
            var result = CheckDatabase(extracted, key, checkVersion);
            if (result != BackupCheck.Ok)
            {
                return result;
            }

            return BackupBundle.VerifyImages(path, key) ? BackupCheck.Ok : BackupCheck.Damaged;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or EndOfStreamException)
        {
            return BackupCheck.Damaged;
        }
        finally
        {
            foreach (var suffix in (string[])["", "-wal", "-shm", "-journal"])
            {
                File.Delete(extracted + suffix);
            }
        }
    }

    private static BackupCheck CheckDatabase(string path, string key, bool checkVersion)
    {
        if (!EstoqDatabase.CanOpen(path, key))
        {
            return BackupCheck.CannotOpen;
        }

        try
        {
            using var connection = new SqliteConnection(EstoqDatabase.ConnectionString(path, key, pooling: false));
            connection.Open();
            if (!string.Equals(Scalar(connection, "PRAGMA quick_check"), "ok", StringComparison.OrdinalIgnoreCase))
            {
                return BackupCheck.Damaged;
            }

            if (!checkVersion)
            {
                return BackupCheck.Ok;
            }

            var known = KnownMigrations();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!known.Contains(reader.GetString(0)))
                {
                    return BackupCheck.NewerVersion;
                }
            }

            return BackupCheck.Ok;
        }
        catch (SqliteException)
        {
            return BackupCheck.Damaged;
        }
    }

    private static HashSet<string> KnownMigrations()
    {
        var options = new DbContextOptionsBuilder<EstoqDbContext>().UseSqlite("Data Source=:memory:").Options;
        using var context = new EstoqDbContext(options);
        return [.. context.Database.GetMigrations()];
    }

    private static string? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
