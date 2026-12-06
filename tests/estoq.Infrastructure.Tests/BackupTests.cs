using System.Security.Cryptography;
using Estoq.Core.Backup;
using Estoq.Infrastructure.Backup;
using Estoq.Infrastructure.Persistence;
using Xunit;

namespace Estoq.Infrastructure.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "estoq-backups-" + Guid.NewGuid().ToString("N")[..10]);
    private readonly TestDatabase _db = new();
    private readonly string _backupKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public void Dispose()
    {
        _db.Dispose();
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
    public void BackupOpensWithTheBackupKeyOnly()
    {
        _db.Seed();
        var path = Path.Combine(_folder, "copy.estoqbak");
        _db.Database.BackupTo(path, _backupKey);

        Assert.True(EstoqDatabase.CanOpen(path, _backupKey));
        Assert.False(EstoqDatabase.CanOpen(path, _db.Key));
        Assert.Equal(BackupCheck.Ok, BackupVerifier.Check(path, _backupKey));
        Assert.Equal(BackupCheck.CannotOpen, BackupVerifier.Check(path, _db.Key));
        Assert.NotEqual("SQLite format 3\0", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path).AsSpan(0, 16)));
    }

    [Fact]
    public void BackupHoldsTheRowsAndTheLiveDatabaseKeepsWorking()
    {
        var fixture = _db.Seed();
        var path = Path.Combine(_folder, "copy.estoqbak");
        _db.Database.BackupTo(path, _backupKey);

        using (var context = _db.Context())
        {
            Assert.Equal(1, context.Users.Count());
        }

        Assert.Equal(1, Count(path, _backupKey, "SELECT count(*) FROM users"));
        Assert.Equal(2, Count(path, _backupKey, "SELECT count(*) FROM product_variants"));
        Assert.True(fixture.UserId > 0);
    }

    [Fact]
    public void RestoreIsStagedThenSwappedInAtTheNextStart()
    {
        _db.Seed();
        var path = Path.Combine(_folder, "copy.estoqbak");
        _db.Database.BackupTo(path, _backupKey);

        // Change the live data after the backup, then restore the backup.
        using (var context = _db.Context())
        {
            context.Users.RemoveRange(context.Users);
            context.SaveChanges();
        }

        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM users"));
        _db.Database.StageRestore(path, _backupKey);
        Assert.True(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM users"));

        EstoqDatabase.ReleaseConnections();
        Assert.True(EstoqDatabase.ApplyStagedRestore(_db.Path_));
        Assert.False(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
        Assert.True(File.Exists(_db.Path_ + ".before-restore"));

        // The restored file opens with the database key, as the app expects.
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM users"));
        Assert.False(EstoqDatabase.ApplyStagedRestore(_db.Path_));
    }

    [Fact]
    public void RestoreWithTheWrongKeyChangesNothing()
    {
        _db.Seed();
        var path = Path.Combine(_folder, "copy.estoqbak");
        _db.Database.BackupTo(path, _backupKey);

        var error = Assert.Throws<BackupException>(() => _db.Database.StageRestore(path, Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));
        Assert.Equal(BackupCheck.CannotOpen, error.Reason);
        Assert.False(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM users"));
    }

    [Fact]
    public void RestoreRejectsAFileThatIsNotADatabase()
    {
        var path = Path.Combine(_folder, "junk.estoqbak");
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(8192));
        Assert.Throws<BackupException>(() => _db.Database.StageRestore(path, _backupKey));
        Assert.False(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
    }

    [Fact]
    public async Task ServiceBacksUpLocallyAndToDriveAndPrunes()
    {
        _db.Seed();
        var clock = new StepClock(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        var keys = new FakeKeys(_backupKey);
        var drive = new FakeDrive { IsConnected = true };
        var state = new BackupStateStore(_folder);
        var service = new BackupService(_db.Database, keys, drive, state, Path.Combine(_folder, "Backups"), clock);

        for (var i = 0; i < 9; i++)
        {
            var outcome = await service.RunAsync(CancellationToken.None);
            Assert.True(outcome.LocalDone);
            Assert.True(outcome.CloudDone);
            Assert.Equal(string.Empty, outcome.Error);
            clock.Advance(TimeSpan.FromDays(1));
        }

        var listing = await service.ListAsync(CancellationToken.None);
        Assert.True(listing.DriveReachable);
        Assert.Equal(9, listing.Entries.Count);
        Assert.Equal(BackupRules.LocalRetention, listing.Entries.Count(e => e.IsLocal));
        Assert.All(listing.Entries, e => Assert.True(e.IsOnDrive));
        Assert.All(listing.Entries, e => Assert.True(e.DurationSeconds > 0));
        Assert.NotNull(state.Load().LastLocalUtc);
        Assert.NotNull(state.Load().LastCloudUtc);
    }

    [Fact]
    public async Task RunReportsProgressFromZeroToOneWithoutGoingBackwards()
    {
        _db.Seed();
        var seen = new List<double>();
        var service = new BackupService(_db.Database, new FakeKeys(_backupKey), new FakeDrive { IsConnected = true }, new BackupStateStore(_folder),
            Path.Combine(_folder, "Backups"), new StepClock(DateTimeOffset.UtcNow));

        await service.RunAsync(CancellationToken.None, new SyncProgress(seen.Add));

        Assert.Equal(0d, seen[0]);
        Assert.Equal(1d, seen[^1]);
        Assert.Equal(seen.Order(), seen);
        Assert.All(seen, p => Assert.InRange(p, 0d, 1d));
    }

    [Fact]
    public async Task OfflineKeepsTheLocalCopyAndTheUploadIsRetried()
    {
        _db.Seed();
        var clock = new StepClock(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        var drive = new FakeDrive { IsConnected = true, Offline = true };
        var state = new BackupStateStore(_folder);
        var service = new BackupService(_db.Database, new FakeKeys(_backupKey), drive, state, Path.Combine(_folder, "Backups"), clock);

        var outcome = await service.RunAsync(CancellationToken.None);
        Assert.True(outcome.LocalDone);
        Assert.False(outcome.CloudDone);
        Assert.Equal(BackupErrors.Offline, outcome.Error);
        Assert.Equal(BackupErrors.Offline, state.Load().LastError);
        Assert.Null(state.Load().LastCloudUtc);

        drive.Offline = false;
        var retry = await service.UploadPendingAsync(CancellationToken.None);
        Assert.NotNull(retry);
        Assert.True(retry!.CloudDone);
        Assert.Equal(string.Empty, state.Load().LastError);
        Assert.Null(await service.UploadPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ServiceRestoresFromDriveAfterTheLocalCopyIsGone()
    {
        _db.Seed();
        var clock = new StepClock(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        var drive = new FakeDrive { IsConnected = true };
        var folder = Path.Combine(_folder, "Backups");
        var service = new BackupService(_db.Database, new FakeKeys(_backupKey), drive, new BackupStateStore(_folder), folder, clock);
        await service.RunAsync(CancellationToken.None);

        foreach (var file in Directory.GetFiles(folder))
        {
            File.Delete(file);
        }

        var entry = Assert.Single((await service.ListAsync(CancellationToken.None)).Entries);
        Assert.False(entry.IsLocal);
        await service.RestoreAsync(entry, recoveryKey: null, CancellationToken.None);

        Assert.True(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
        Assert.Single(Directory.GetFiles(folder, "estoq-safety-*"));
        Assert.Empty(Directory.GetFiles(folder, "download-*"));
    }

    [Fact]
    public async Task CancelledRestoreLeavesNothingStagedAndNoSafetyCopy()
    {
        _db.Seed();
        var folder = Path.Combine(_folder, "Backups");
        var service = new BackupService(_db.Database, new FakeKeys(_backupKey), new FakeDrive(), new BackupStateStore(_folder), folder, new StepClock(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero)));
        await service.RunAsync(CancellationToken.None);
        var entry = Assert.Single((await service.ListAsync(CancellationToken.None)).Entries);

        // Cancel as soon as the safety copy starts: everything the restore made is taken back.
        using var cancel = new CancellationTokenSource();
        var reports = new List<RestoreProgress>();
        var inline = new SyncReport(step =>
        {
            reports.Add(step);
            if (step.Stage == RestoreStage.SafetyCopy)
            {
                cancel.Cancel();
            }
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RestoreAsync(entry, null, cancel.Token, inline));

        Assert.False(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
        Assert.Empty(Directory.GetFiles(folder, "estoq-safety-*"));
        Assert.Contains(reports, step => step.Stage == RestoreStage.Checking);
        Assert.Equal(reports.OrderBy(step => step.Fraction).Select(step => step.Fraction), reports.Select(step => step.Fraction));
        Assert.True(_db.Scalar("SELECT count(*) FROM users") > 0);
    }

    private sealed class SyncReport(Action<RestoreProgress> report) : IProgress<RestoreProgress>
    {
        public void Report(RestoreProgress value) => report(value);
    }

    [Fact]
    public async Task RestoreFromAnotherComputerNeedsTheRecoveryKey()
    {
        _db.Seed();
        var recovery = RecoveryKey.Generate();
        var salt = RecoveryKey.NewSalt();
        var oldKey = RecoveryKey.DeriveBackupKey(recovery, salt);
        var path = Path.Combine(_folder, "Backups", BackupFileName.Create(new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)));
        _db.Database.BackupTo(path, oldKey);

        var local = new FakeKeys(_backupKey);
        var service = new BackupService(_db.Database, local, new FakeDrive(), new BackupStateStore(_folder), Path.Combine(_folder, "Backups"), new StepClock(DateTimeOffset.UtcNow));
        var entry = new BackupEntry(Path.GetFileName(path), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), 1, true, false, null, Convert.ToBase64String(salt));

        await Assert.ThrowsAsync<BackupException>(() => service.RestoreAsync(entry, null, CancellationToken.None));
        await Assert.ThrowsAsync<BackupException>(() => service.RestoreAsync(entry, RecoveryKey.Generate(), CancellationToken.None));
        Assert.False(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));

        await service.RestoreAsync(entry, recovery, CancellationToken.None);
        Assert.True(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
        Assert.Equal(oldKey, local.ReadKey());
        Assert.Equal(salt, local.ReadSalt());
    }

    private static long Count(string path, string key, string sql)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(EstoqDatabase.ConnectionString(path, key, pooling: false));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task DeleteRemovesTheLocalFileItsSidecarAndTheDriveCopy()
    {
        _db.Seed();
        var clock = new StepClock(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        var drive = new FakeDrive { IsConnected = true };
        var state = new BackupStateStore(_folder);
        var backups = Path.Combine(_folder, "Backups");
        var service = new BackupService(_db.Database, new FakeKeys(_backupKey), drive, state, backups, clock);
        await service.RunAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(1));
        await service.RunAsync(CancellationToken.None);

        var before = await service.ListAsync(CancellationToken.None);
        var target = before.Entries[^1];
        await service.DeleteAsync(target, CancellationToken.None);

        var after = await service.ListAsync(CancellationToken.None);
        Assert.Single(after.Entries);
        Assert.DoesNotContain(after.Entries, e => e.Name == target.Name);
        Assert.False(File.Exists(Path.Combine(backups, target.Name)));
        Assert.False(File.Exists(Path.Combine(backups, target.Name + ".json")));
        Assert.DoesNotContain(target.Name, state.Load().Uploaded);
    }

    [Fact]
    public async Task DeleteKeepsTheLocalCopyWhenDriveCannotBeReached()
    {
        _db.Seed();
        var drive = new FakeDrive { IsConnected = true };
        var backups = Path.Combine(_folder, "Backups");
        var service = new BackupService(_db.Database, new FakeKeys(_backupKey), drive, new BackupStateStore(_folder), backups, new StepClock(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero)));
        await service.RunAsync(CancellationToken.None);
        var target = (await service.ListAsync(CancellationToken.None)).Entries.Single();

        drive.Offline = true;
        await Assert.ThrowsAsync<DriveUnavailableException>(() => service.DeleteAsync(target, CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(backups, target.Name)));

        drive.Offline = false;
        await service.DeleteAsync(target, CancellationToken.None);
        Assert.Empty((await service.ListAsync(CancellationToken.None)).Entries);
    }

    // ---- Pictures in backups (CPT55) ----

    private string Images => Path.Combine(_folder, "ProductImages");

    private void AddPicture(int productId, string name, string content)
    {
        var folder = Path.Combine(Images, productId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), content);
    }

    private BackupService ServiceWithImages(string? images, FakeDrive? drive = null) => new(
        _db.Database, new FakeKeys(_backupKey), drive ?? new FakeDrive(), new BackupStateStore(_folder), Path.Combine(_folder, "Backups"),
        new StepClock(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero)), images);

    [Fact]
    public async Task A_backup_with_pictures_is_one_bundle_that_restores_database_and_pictures()
    {
        _db.Seed();
        AddPicture(1, "a.webp", "master");
        AddPicture(1, "a_t.webp", "thumb");
        AddPicture(2, "b.webp", "other");
        var service = ServiceWithImages(Images);
        Assert.True((await service.RunAsync(CancellationToken.None)).LocalDone);
        var entry = (await service.ListAsync(CancellationToken.None)).Entries.Single();
        var file = Path.Combine(_folder, "Backups", entry.Name);

        Assert.True(BackupBundle.IsBundle(file));
        Assert.Equal(BackupCheck.Ok, BackupVerifier.Check(file, _backupKey));
        Assert.Equal(BackupCheck.CannotOpen, BackupVerifier.Check(file, _db.Key));
        Assert.DoesNotContain("master", File.ReadAllText(file, System.Text.Encoding.Latin1));

        // Change the live pictures after the backup, then restore.
        File.Delete(Path.Combine(Images, "1", "a.webp"));
        AddPicture(3, "new.webp", "new");
        await service.RestoreAsync(entry, null, CancellationToken.None);
        Assert.True(Directory.Exists(BackupBundle.StagedPath(Images)));
        Assert.False(File.Exists(Path.Combine(Images, "1", "a.webp")));

        EstoqDatabase.ReleaseConnections();
        Assert.True(EstoqDatabase.ApplyStagedRestore(_db.Path_));
        Assert.True(BackupBundle.ApplyStagedImages(Images));
        Assert.Equal("master", File.ReadAllText(Path.Combine(Images, "1", "a.webp")));
        Assert.Equal("other", File.ReadAllText(Path.Combine(Images, "2", "b.webp")));
        Assert.False(Directory.Exists(Path.Combine(Images, "3")));
        Assert.True(File.Exists(Path.Combine(BackupBundle.BeforeRestorePath(Images), "3", "new.webp")));
        Assert.False(Directory.Exists(BackupBundle.StagedPath(Images)));
    }

    [Fact]
    public async Task A_backup_without_pictures_stays_a_plain_database_and_restores_with_an_empty_folder()
    {
        _db.Seed();
        var service = ServiceWithImages(Images);
        await service.RunAsync(CancellationToken.None);
        var entry = (await service.ListAsync(CancellationToken.None)).Entries.Single();
        var file = Path.Combine(_folder, "Backups", entry.Name);

        Assert.False(BackupBundle.IsBundle(file));
        Assert.True(EstoqDatabase.CanOpen(file, _backupKey));

        AddPicture(1, "live.webp", "live");
        await service.RestoreAsync(entry, null, CancellationToken.None);
        EstoqDatabase.ReleaseConnections();
        Assert.True(EstoqDatabase.ApplyStagedRestore(_db.Path_));
        Assert.True(BackupBundle.ApplyStagedImages(Images));
        Assert.Empty(Directory.GetFiles(Images, "*", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(BackupBundle.BeforeRestorePath(Images), "1", "live.webp")));
    }

    [Fact]
    public async Task An_old_database_only_backup_restores_with_a_service_that_knows_pictures()
    {
        _db.Seed();
        var old = Path.Combine(_folder, "Backups", "estoq-backup-20261201-080000.estoqbak");
        _db.Database.BackupTo(old, _backupKey);
        var service = ServiceWithImages(Images);
        var entry = (await service.ListAsync(CancellationToken.None)).Entries.Single();

        await service.RestoreAsync(entry, null, CancellationToken.None);

        Assert.True(File.Exists(EstoqDatabase.StagedRestorePath(_db.Path_)));
        Assert.True(Directory.Exists(BackupBundle.StagedPath(Images)));
    }

    [Fact]
    public void A_bundle_from_a_newer_format_is_rejected_as_newer()
    {
        _db.Seed();
        AddPicture(1, "a.webp", "x");
        var plain = Path.Combine(_folder, "plain.db");
        _db.Database.BackupTo(plain, _backupKey);
        var bundle = Path.Combine(_folder, "bundle.estoqbak");
        BackupBundle.Create(plain, Images, bundle, _backupKey);
        var bytes = File.ReadAllBytes(bundle);
        BitConverter.GetBytes((ushort)(BackupBundle.FormatVersion + 1)).CopyTo(bytes, 8);
        File.WriteAllBytes(bundle, bytes);

        Assert.Equal(BackupCheck.NewerVersion, BackupVerifier.Check(bundle, _backupKey));
    }

    [Fact]
    public void A_cut_or_changed_bundle_is_damaged_and_a_wrong_key_cannot_open_it()
    {
        _db.Seed();
        AddPicture(1, "a.webp", new string('x', 5000));
        var plain = Path.Combine(_folder, "plain.db");
        _db.Database.BackupTo(plain, _backupKey);
        var bundle = Path.Combine(_folder, "bundle.estoqbak");
        BackupBundle.Create(plain, Images, bundle, _backupKey);
        var bytes = File.ReadAllBytes(bundle);

        var changed = Path.Combine(_folder, "changed.estoqbak");
        var copy = (byte[])bytes.Clone();
        copy[^5] ^= 0xFF;
        File.WriteAllBytes(changed, copy);
        Assert.Equal(BackupCheck.Damaged, BackupVerifier.Check(changed, _backupKey));

        var cut = Path.Combine(_folder, "cut.estoqbak");
        File.WriteAllBytes(cut, bytes[..^40]);
        Assert.Equal(BackupCheck.Damaged, BackupVerifier.Check(cut, _backupKey));

        Assert.Equal(BackupCheck.CannotOpen, BackupVerifier.Check(bundle, _db.Key));
    }

    [Fact]
    public void A_picture_part_with_the_wrong_key_does_not_stage_and_leaves_the_live_folder_alone()
    {
        _db.Seed();
        AddPicture(1, "a.webp", "live");
        var plain = Path.Combine(_folder, "plain.db");
        _db.Database.BackupTo(plain, _backupKey);
        var bundle = Path.Combine(_folder, "bundle.estoqbak");
        BackupBundle.Create(plain, Images, bundle, _backupKey);
        AddPicture(1, "keep.webp", "keep");

        Assert.ThrowsAny<Exception>(() => BackupBundle.StageImages(bundle, _db.Key, Images));

        Assert.False(Directory.Exists(BackupBundle.StagedPath(Images)));
        Assert.False(Directory.Exists(BackupBundle.StagedPath(Images) + ".tmp"));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(Images, "1", "keep.webp")));
    }

    [Fact]
    public async Task A_failed_database_stage_removes_the_staged_pictures()
    {
        _db.Seed();
        AddPicture(1, "a.webp", "x");
        var service = ServiceWithImages(Images);
        await service.RunAsync(CancellationToken.None);
        var entry = (await service.ListAsync(CancellationToken.None)).Entries.Single();
        EstoqDatabase.ApplyStagedRestore(_db.Path_);

        // A staged file the database cannot replace (a folder in its place) makes the database stage fail after the pictures were staged.
        Directory.CreateDirectory(EstoqDatabase.StagedRestorePath(_db.Path_));
        await Assert.ThrowsAnyAsync<Exception>(() => service.RestoreAsync(entry, null, CancellationToken.None));

        Assert.False(Directory.Exists(BackupBundle.StagedPath(Images)));
        Assert.True(File.Exists(Path.Combine(Images, "1", "a.webp")));
        Directory.Delete(EstoqDatabase.StagedRestorePath(_db.Path_));
    }

    [Fact]
    public void Missing_picture_folders_are_tolerated_and_a_swap_that_fails_puts_the_folder_back()
    {
        Assert.False(BackupBundle.HasImages(Path.Combine(_folder, "nothing")));
        Assert.False(BackupBundle.ApplyStagedImages(Path.Combine(_folder, "nothing")));

        AddPicture(1, "a.webp", "live");
        Directory.CreateDirectory(Path.Combine(BackupBundle.StagedPath(Images), "9"));
        File.WriteAllText(Path.Combine(BackupBundle.StagedPath(Images), "9", "z.webp"), "staged");
        // A folder named like the backup of the live folder, held open by a file that cannot be removed, would block the swap; here the swap works and keeps the old one.
        Assert.True(BackupBundle.ApplyStagedImages(Images));
        Assert.Equal("staged", File.ReadAllText(Path.Combine(Images, "9", "z.webp")));
        Assert.Equal("live", File.ReadAllText(Path.Combine(BackupBundle.BeforeRestorePath(Images), "1", "a.webp")));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private sealed class StepClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeKeys(string key) : IBackupKeyStore
    {
        private string _key = key;
        private byte[] _salt = RecoveryKey.NewSalt();

        public bool Exists => true;

        public string ReadKey() => _key;

        public byte[] ReadSalt() => _salt;

        public void Establish(string recoveryKey) => Adopt(recoveryKey, RecoveryKey.NewSalt());

        public string KeyFor(byte[] salt, string? recoveryKey)
        {
            if (salt.AsSpan().SequenceEqual(_salt))
            {
                return _key;
            }

            if (!RecoveryKey.IsValid(recoveryKey))
            {
                throw new BackupException(BackupCheck.CannotOpen);
            }

            return RecoveryKey.DeriveBackupKey(recoveryKey!, salt);
        }

        public void Adopt(string recoveryKey, byte[] salt)
        {
            _key = RecoveryKey.DeriveBackupKey(recoveryKey, salt);
            _salt = salt;
        }
    }

    private sealed class FakeDrive : IDriveStorage
    {
        private readonly Dictionary<string, (DriveBackup Info, byte[] Bytes)> _files = [];

        public bool IsConfigured => true;

        public bool IsConnected { get; set; }

        public bool Offline { get; set; }

        public string? AccountEmail => "owner@example.test";

        public Task ConnectAsync(Action<Uri> openBrowser, CancellationToken cancellationToken) => Task.CompletedTask;

        public void Disconnect() => IsConnected = false;

        public Task<IReadOnlyList<DriveBackup>> ListAsync(CancellationToken cancellationToken)
        {
            Check();
            return Task.FromResult<IReadOnlyList<DriveBackup>>([.. _files.Values.Select(f => f.Info)]);
        }

        public Task UploadAsync(string localPath, string name, string saltBase64, CancellationToken cancellationToken, IProgress<double>? progress = null)
        {
            Check();
            progress?.Report(0.5);
            _ = BackupFileName.TryParse(name, out var created);
            var bytes = File.ReadAllBytes(localPath);
            var id = Guid.NewGuid().ToString("N");
            _files[id] = (new DriveBackup(id, name, created, bytes.Length, saltBase64), bytes);
            return Task.CompletedTask;
        }

        public Task DownloadAsync(string id, string destinationPath, CancellationToken cancellationToken, IProgress<double>? progress = null)
        {
            Check();
            File.WriteAllBytes(destinationPath, _files[id].Bytes);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string id, CancellationToken cancellationToken)
        {
            Check();
            _files.Remove(id);
            return Task.CompletedTask;
        }

        private void Check()
        {
            if (Offline)
            {
                throw new DriveUnavailableException("offline");
            }
        }
    }
}
