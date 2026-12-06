using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Estoq.Core.Backup;

namespace Estoq.Infrastructure.Backup;

/// <summary>The database operations a backup needs (implemented by <c>EstoqDatabase</c>).</summary>
public interface IBackupSource
{
    /// <summary>Writes a consistent copy of the live database encrypted with <paramref name="destinationKey"/>.</summary>
    void BackupTo(string destinationPath, string destinationKey, IProgress<double>? progress = null);

    /// <summary>Validates a backup and prepares it for the next start.</summary>
    void StageRestore(string backupPath, string backupKey);
}

/// <summary>A backup the owner can restore: on this computer, on Google Drive, or both.</summary>
public sealed record BackupEntry(string Name, DateTime CreatedUtc, long SizeBytes, bool IsLocal, bool IsOnDrive, string? DriveId, string? SaltBase64, double? DurationSeconds = null);

/// <summary>The backups found, and whether Google Drive could be asked.</summary>
public sealed record BackupListing(IReadOnlyList<BackupEntry> Entries, bool DriveReachable);

/// <summary>How a backup run ended. <see cref="Error"/> is one of <see cref="BackupErrors"/> or empty.</summary>
public sealed record BackupOutcome(bool LocalDone, bool CloudAttempted, bool CloudDone, string Error);

public static class BackupErrors
{
    public const string Offline = "offline";
    public const string Auth = "auth";
    public const string Failed = "failed";
}

/// <summary>
/// Makes, uploads, prunes and restores backups (docs/features/backup.md). Every run first writes an encrypted local copy to the backups folder,
/// verified before it counts; then, when Google Drive is connected, uploads it. An upload that fails (offline, signed out) leaves the local copy and
/// is retried by <see cref="UploadPendingAsync"/>. Old copies are pruned after a successful run: 7 local, 30 on Drive.
/// When <c>imagesFolder</c> is given and holds pictures, they travel in the same file (<see cref="BackupBundle"/>); a restore stages them beside the database.
/// </summary>
public sealed class BackupService(
    IBackupSource source, IBackupKeyStore keys, IDriveStorage drive, BackupStateStore state, string folder, TimeProvider clock, string? imagesFolder = null) : IDisposable
{
    private readonly SemaphoreSlim _busy = new(1, 1);

    public void Dispose() => _busy.Dispose();

    public string Folder => folder;

    /// <summary>One full run: local copy, then upload when connected. Runs one at a time; a second call waits.</summary>
    public async Task<BackupOutcome> RunAsync(CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        if (!keys.Exists)
        {
            throw new InvalidOperationException("The backup key has not been created yet.");
        }

        await _busy.WaitAsync(cancellationToken);
        try
        {
            var started = Stopwatch.GetTimestamp();
            var now = clock.GetUtcNow().UtcDateTime;
            var name = BackupFileName.Create(now);
            var finalPath = Path.Combine(folder, name);
            var temporary = finalPath + ".tmp";
            var databaseTemporary = finalPath + ".db.tmp";
            var key = keys.ReadKey();

            // Progress: copying the pages, then checking the copy, then (when Drive is connected) the upload.
            var upload = drive.IsConnected;
            var copyEnd = upload ? 0.4 : 0.6;
            var checkEnd = upload ? 0.7 : 1.0;
            progress?.Report(0);
            try
            {
                await Task.Run(() =>
                {
                    source.BackupTo(databaseTemporary, key, progress is null ? null : new Inline(p => progress.Report(p * copyEnd)));
                    if (BackupBundle.HasImages(imagesFolder))
                    {
                        BackupBundle.Create(databaseTemporary, imagesFolder!, temporary, key);
                        File.Delete(databaseTemporary);
                    }
                    else
                    {
                        File.Move(databaseTemporary, temporary, overwrite: true);
                    }
                }, cancellationToken);
                progress?.Report(copyEnd);
                if (await CheckWithProgressAsync(temporary, key, copyEnd, checkEnd, progress, cancellationToken) != BackupCheck.Ok)
                {
                    throw new BackupException(BackupCheck.Damaged);
                }

                progress?.Report(checkEnd);

                File.Move(temporary, finalPath, overwrite: true);
                File.WriteAllText(SidecarPath(finalPath), JsonSerializer.Serialize(new Sidecar(Convert.ToBase64String(keys.ReadSalt()))));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                DeleteQuietly(temporary);
                DeleteQuietly(databaseTemporary);
                state.Update(s => s.LastError = BackupErrors.Failed);
                return new BackupOutcome(false, false, false, BackupErrors.Failed);
            }

            state.Update(s =>
            {
                s.LastLocalUtc = now;
                s.History.RemoveAll(d => d < now.AddDays(-BackupHeatmap.HistoryDays));
                s.History.Add(now);
            });
            PruneLocal();
            var cloud = await UploadCoreAsync(finalPath, name, cancellationToken, progress is null ? null : new Inline(p => progress.Report(checkEnd + (p * (1 - checkEnd)))));
            progress?.Report(1);
            RecordDuration(name, now, Stopwatch.GetElapsedTime(started), add: false);
            return new BackupOutcome(true, drive.IsConnected, cloud.Done, cloud.Error);
        }
        finally
        {
            _busy.Release();
        }
    }

    /// <summary>Uploads the newest local backup that is not on Drive yet (after being offline). Does nothing when not connected or nothing is waiting.</summary>
    public async Task<BackupOutcome?> UploadPendingAsync(CancellationToken cancellationToken)
    {
        if (!drive.IsConnected)
        {
            return null;
        }

        await _busy.WaitAsync(cancellationToken);
        try
        {
            var uploaded = state.Load().Uploaded;
            var newest = LocalEntries().OrderByDescending(e => e.CreatedUtc).FirstOrDefault();
            if (newest is null || uploaded.Contains(newest.Name, StringComparer.Ordinal))
            {
                return null;
            }

            var started = Stopwatch.GetTimestamp();
            var cloud = await UploadCoreAsync(Path.Combine(folder, newest.Name), newest.Name, cancellationToken);
            RecordDuration(newest.Name, newest.CreatedUtc, Stopwatch.GetElapsedTime(started), add: true);
            return new BackupOutcome(true, true, cloud.Done, cloud.Error);
        }
        finally
        {
            _busy.Release();
        }
    }

    public async Task<BackupListing> ListAsync(CancellationToken cancellationToken)
    {
        var entries = LocalEntries().ToDictionary(e => e.Name, StringComparer.Ordinal);
        var reachable = !drive.IsConnected;
        if (drive.IsConnected)
        {
            try
            {
                foreach (var file in await drive.ListAsync(cancellationToken))
                {
                    if (!BackupFileName.TryParse(file.Name, out var created))
                    {
                        continue;
                    }

                    entries[file.Name] = entries.TryGetValue(file.Name, out var local)
                        ? local with { IsOnDrive = true, DriveId = file.Id, SaltBase64 = local.SaltBase64 ?? file.SaltBase64 }
                        : new BackupEntry(file.Name, created, file.SizeBytes, false, true, file.Id, file.SaltBase64);
                }

                reachable = true;
            }
            catch (Exception error) when (error is DriveUnavailableException or DriveAuthException)
            {
                reachable = false;
            }
        }

        var durations = state.Load().Durations;
        return new BackupListing(
            [.. entries.Values.OrderByDescending(e => e.CreatedUtc).Select(e => durations.TryGetValue(e.Name, out var seconds) ? e with { DurationSeconds = seconds } : e)],
            reachable);
    }

    /// <summary>
    /// Removes every copy of <paramref name="entry"/>: the one on Google Drive first (when it fails the local copy stays, so nothing is half removed
    /// without the caller knowing), then the file on this computer with its sidecar.
    /// </summary>
    /// <exception cref="DriveUnavailableException">The copy on Google Drive could not be removed because it cannot be reached.</exception>
    /// <exception cref="DriveAuthException">Google Drive refused the stored sign-in.</exception>
    public async Task DeleteAsync(BackupEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await _busy.WaitAsync(cancellationToken);
        try
        {
            if (entry.DriveId is { } id)
            {
                await drive.DeleteAsync(id, cancellationToken);
            }

            var path = Path.Combine(folder, entry.Name);
            DeleteQuietly(path);
            DeleteQuietly(SidecarPath(path));
            state.Update(s => s.Uploaded.RemoveAll(n => string.Equals(n, entry.Name, StringComparison.Ordinal)));
        }
        finally
        {
            _busy.Release();
        }
    }

    /// <summary>
    /// Stages a restore of <paramref name="entry"/>: gets the file (downloading it from Drive when needed), opens it with the key (the stored key, or one
    /// derived from <paramref name="recoveryKey"/> when the backup came from another computer), saves a safety copy of the current data, and hands the
    /// verified file to the database for the next start. The caller then restarts the app.
    /// </summary>
    /// <exception cref="BackupException">The backup cannot be opened with the key, is damaged, or comes from a newer estoq.</exception>
    public async Task RestoreAsync(BackupEntry entry, string? recoveryKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!keys.Exists)
        {
            throw new InvalidOperationException("The backup key has not been created yet.");
        }

        await _busy.WaitAsync(cancellationToken);
        string? downloaded = null;
        try
        {
            var salt = entry.SaltBase64 is { Length: > 0 } text ? Convert.FromBase64String(text) : keys.ReadSalt();
            var key = keys.KeyFor(salt, recoveryKey);
            string path;
            if (entry.IsLocal && File.Exists(Path.Combine(folder, entry.Name)))
            {
                path = Path.Combine(folder, entry.Name);
            }
            else if (entry.DriveId is { } id)
            {
                Directory.CreateDirectory(folder);
                downloaded = Path.Combine(folder, "download-" + entry.Name + ".tmp");
                await drive.DownloadAsync(id, downloaded, cancellationToken);
                path = downloaded;
            }
            else
            {
                throw new BackupException("The backup file is not available.");
            }

            var check = BackupVerifier.Check(path, key);
            if (check != BackupCheck.Ok)
            {
                throw new BackupException(check);
            }

            // The safety copy holds the database only: the pictures in use are kept as ProductImages.before-restore when the restore is swapped in.
            var safety = Path.Combine(folder, "estoq-safety-" + clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + BackupFileName.Extension);
            var currentKey = keys.ReadKey();
            await Task.Run(() => source.BackupTo(safety, currentKey), cancellationToken);
            await Task.Run(() => StageRestoreFiles(path, key), cancellationToken);

            if (!salt.AsSpan().SequenceEqual(keys.ReadSalt()))
            {
                // From now on this computer's backups open with the same recovery key as the restored ones.
                keys.Adopt(recoveryKey!, salt);
            }
        }
        finally
        {
            if (downloaded is not null)
            {
                DeleteQuietly(downloaded);
            }

            _busy.Release();
        }
    }

    /// <summary>
    /// Stages the pictures first, then the database; if the database cannot be staged the staged pictures are removed again, so a failed restore leaves
    /// nothing half staged and never touches the live folder. A plain database backup stages an empty picture folder (its database has no picture rows).
    /// </summary>
    private void StageRestoreFiles(string path, string key)
    {
        var databasePath = path;
        var extracted = path + ".restore-db.tmp";
        try
        {
            if (BackupBundle.IsBundle(path))
            {
                BackupBundle.ExtractDatabase(path, extracted);
                databasePath = extracted;
            }

            if (imagesFolder is not null)
            {
                BackupBundle.StageImages(path, key, imagesFolder);
            }

            try
            {
                source.StageRestore(databasePath, key);
            }
            catch
            {
                if (imagesFolder is not null)
                {
                    BackupBundle.DiscardStagedImages(imagesFolder);
                }

                throw;
            }
        }
        finally
        {
            DeleteQuietly(extracted);
        }
    }

    /// <summary>
    /// Checks the copy away from the calling (UI) thread. The check cannot say how far along it is, so the bar creeps towards the end of its range
    /// at the pace a check of a file this size usually takes, instead of standing still.
    /// </summary>
    private static async Task<BackupCheck> CheckWithProgressAsync(string path, string key, double from, double to, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (progress is null)
        {
            return await Task.Run(() => BackupVerifier.Check(path, key), cancellationToken);
        }

        using var stop = new CancellationTokenSource();
        var expectedSeconds = Math.Max(2d, new FileInfo(path).Length / 60_000_000d);
        var creep = Task.Run(async () =>
        {
            var started = Stopwatch.StartNew();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            try
            {
                while (await timer.WaitForNextTickAsync(stop.Token))
                {
                    progress.Report(from + ((to - from) * 0.95 * (1 - Math.Exp(-started.Elapsed.TotalSeconds / expectedSeconds))));
                }
            }
            catch (OperationCanceledException)
            {
                // The check finished.
            }
        }, CancellationToken.None);

        try
        {
            return await Task.Run(() => BackupVerifier.Check(path, key), cancellationToken);
        }
        finally
        {
            await stop.CancelAsync();
            await creep;
        }
    }

    private async Task<(bool Done, string Error)> UploadCoreAsync(string path, string name, CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        if (!drive.IsConnected)
        {
            return (false, string.Empty);
        }

        try
        {
            var salt = Convert.ToBase64String(keys.ReadSalt());
            await drive.UploadAsync(path, name, salt, cancellationToken, progress);
            var now = clock.GetUtcNow().UtcDateTime;
            state.Update(s =>
            {
                s.LastCloudUtc = now;
                s.LastError = string.Empty;
                if (BackupFileName.TryParse(name, out var created) && !s.CloudHistory.Contains(created))
                {
                    s.CloudHistory.RemoveAll(d => d < now.AddDays(-BackupHeatmap.HistoryDays));
                    s.CloudHistory.Add(created);
                }

                if (!s.Uploaded.Contains(name, StringComparer.Ordinal))
                {
                    s.Uploaded.Add(name);
                }

                s.Uploaded.RemoveAll(n => !File.Exists(Path.Combine(folder, n)));
            });
            await PruneDriveAsync(cancellationToken);
            return (true, string.Empty);
        }
        catch (DriveUnavailableException)
        {
            state.Update(s => s.LastError = BackupErrors.Offline);
            return (false, BackupErrors.Offline);
        }
        catch (DriveAuthException)
        {
            state.Update(s => s.LastError = BackupErrors.Auth);
            return (false, BackupErrors.Auth);
        }
    }

    private async Task PruneDriveAsync(CancellationToken cancellationToken)
    {
        try
        {
            var files = (await drive.ListAsync(cancellationToken)).Where(f => BackupFileName.TryParse(f.Name, out _)).ToList();
            foreach (var old in BackupRules.Excess(files, BackupRules.Nearest(BackupRules.CloudChoices, state.Load().CloudKeep), f => f.CreatedUtc))
            {
                await drive.DeleteAsync(old.Id, cancellationToken);
            }
        }
        catch (Exception error) when (error is DriveUnavailableException or DriveAuthException)
        {
            // Pruning is best effort; the next successful upload tries again.
        }
    }

    private void PruneLocal()
    {
        foreach (var old in BackupRules.Excess(LocalEntries(), BackupRules.Nearest(BackupRules.LocalChoices, state.Load().LocalKeep), e => e.CreatedUtc))
        {
            DeleteQuietly(Path.Combine(folder, old.Name));
            DeleteQuietly(SidecarPath(Path.Combine(folder, old.Name)));
        }
    }

    private List<BackupEntry> LocalEntries()
    {
        var list = new List<BackupEntry>();
        if (!Directory.Exists(folder))
        {
            return list;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*" + BackupFileName.Extension))
        {
            var name = Path.GetFileName(file);
            if (!BackupFileName.TryParse(name, out var created))
            {
                continue;
            }

            var uploaded = state.Load().Uploaded.Contains(name, StringComparer.Ordinal);
            list.Add(new BackupEntry(name, created, new FileInfo(file).Length, true, uploaded, null, ReadSalt(file)));
        }

        return list;
    }

    /// <summary>Remembers how long a backup took. A retried upload adds its time to the run it belongs to.</summary>
    private void RecordDuration(string name, DateTime createdUtc, TimeSpan elapsed, bool add) =>
        state.Update(s =>
        {
            s.Durations.TryGetValue(name, out var before);
            s.Durations[name] = (add ? before : 0) + elapsed.TotalSeconds;
            foreach (var old in s.Durations.Keys.Where(k => BackupFileName.TryParse(k, out var made) && made < createdUtc.AddDays(-BackupHeatmap.HistoryDays)).ToList())
            {
                s.Durations.Remove(old);
            }
        });

    private static string SidecarPath(string backupPath) => backupPath + ".json";

    private static string? ReadSalt(string backupPath)
    {
        try
        {
            var path = SidecarPath(backupPath);
            return File.Exists(path) ? JsonSerializer.Deserialize<Sidecar>(File.ReadAllText(path))?.Salt : null;
        }
        catch (Exception error) when (error is JsonException or IOException)
        {
            return null;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Left for the next run.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed record Sidecar(string Salt);

    // Runs the callback on the calling thread, in order (Progress<T> would post it to the thread pool and could reorder the reports).
    private sealed class Inline(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
