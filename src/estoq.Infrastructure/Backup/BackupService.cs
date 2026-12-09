using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Estoq.Core.Backup;
using Estoq.Core.Catalog;
using Estoq.Infrastructure.Catalog;

namespace Estoq.Infrastructure.Backup;

/// <summary>The database operations a backup needs (implemented by <c>EstoqDatabase</c>).</summary>
public interface IBackupSource
{
    /// <summary>Writes a consistent copy of the live database encrypted with <paramref name="destinationKey"/>.</summary>
    void BackupTo(string destinationPath, string destinationKey, IProgress<double>? progress = null);

    /// <summary>Validates a backup and prepares it for the next start. Cancelling leaves nothing staged. Progress is 0 to 1 for this step.</summary>
    void StageRestore(string backupPath, string backupKey, IProgress<RestoreProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Removes a staged restore that will not be used.</summary>
    void DiscardStagedRestore();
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

    /// <summary>Both "Back up locally" and "Back up online" are Not active (or Drive is not connected), so nothing was backed up.</summary>
    public const string NothingActive = "inactive";

    /// <summary>The local copy is fine but Google Drive rejected or could not finish the upload for a reason other than being offline or signed out.</summary>
    public const string UploadFailed = "upload";

    /// <summary><see cref="BackupState.LastErrorDetail"/> when the disk ran out of space.</summary>
    public const string DiskFull = "disk_full";
}

/// <summary>
/// Makes, uploads, prunes and restores backups (docs/features/backup.md). Every run first writes an encrypted local copy to the backups folder,
/// verified before it counts; then, when Google Drive is connected, uploads it. An upload that fails (offline, signed out) leaves the local copy and
/// is retried by <see cref="UploadPendingAsync"/>. Old copies are pruned after a successful run: 7 local, 30 on Drive.
/// When <c>imagesFolder</c> is given and holds pictures, they travel in the same file (<see cref="BackupBundle"/>); a restore stages them beside the database.
/// </summary>
public sealed class BackupService(
    IBackupSource source, IBackupKeyStore keys, IDriveStorage drive, BackupStateStore state, string folder, TimeProvider clock, string? imagesFolder = null, CatalogSync? catalog = null) : IDisposable
{
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly SemaphoreSlim _catalogBusy = new(1, 1);

    public void Dispose()
    {
        _busy.Dispose();
        _catalogBusy.Dispose();
    }

    public string Folder => folder;

    /// <summary>True when backups are made on this computer (the setting is not "Not active").</summary>
    public bool LocalActive => BackupRules.Nearest(BackupRules.LocalChoices, state.Load().LocalKeep) != BackupRules.NotActive;

    /// <summary>True when backups go to Google Drive: Drive is connected and the setting is not "Not active".</summary>
    public bool CloudActive => drive.IsConnected && BackupRules.Nearest(BackupRules.CloudChoices, state.Load().CloudKeep) != BackupRules.NotActive;

    /// <summary>
    /// One full run: local copy, then upload when connected. Runs one at a time; a second call waits. Cancelling before the copy is saved discards it
    /// (<see cref="OperationCanceledException"/>); cancelling during the upload keeps the saved local copy and returns without the cloud part.
    /// </summary>
    /// <param name="stages">Receives the step the run is on.</param>
    public async Task<BackupOutcome> RunAsync(CancellationToken cancellationToken, IProgress<double>? progress = null, IProgress<BackupStage>? stages = null)
    {
        if (!keys.Exists)
        {
            throw new InvalidOperationException("The backup key has not been created yet.");
        }

        if (!LocalActive && !CloudActive)
        {
            // Nothing to do, and nothing wrong: both destinations are Not active.
            return new BackupOutcome(false, false, false, BackupErrors.NothingActive);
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
            var upload = CloudActive;
            var copyEnd = upload ? 0.4 : 0.6;
            var checkEnd = upload ? 0.7 : 1.0;
            progress?.Report(0);
            var step = "copy";
            stages?.Report(BackupStage.Copying);
            try
            {
                var encrypting = false;
                await Task.Run(() =>
                {
                    source.BackupTo(databaseTemporary, key, new Inline(p =>
                    {
                        // The second half of the copy step re-encrypts the copy with the backup key.
                        if (!encrypting && p >= 0.5)
                        {
                            encrypting = true;
                            stages?.Report(BackupStage.Encrypting);
                        }

                        progress?.Report(p * copyEnd);
                    }));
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
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(copyEnd);
                step = "check";
                stages?.Report(BackupStage.Checking);
                var check = await CheckWithProgressAsync(temporary, key, copyEnd, checkEnd, progress, cancellationToken);
                if (check != BackupCheck.Ok)
                {
                    // The real reason (cannot open, damaged), not always "damaged": it is shown to the owner.
                    throw new BackupException(check);
                }

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(checkEnd);

                step = "save";
                stages?.Report(BackupStage.Saving);
                File.Move(temporary, finalPath, overwrite: true);
                File.WriteAllText(SidecarPath(finalPath), JsonSerializer.Serialize(new Sidecar(Convert.ToBase64String(keys.ReadSalt()))));
            }
            catch (OperationCanceledException)
            {
                // Cancelled before the copy was saved: nothing is kept.
                DeleteQuietly(temporary);
                DeleteQuietly(databaseTemporary);
                throw;
            }
            catch (Exception error)
            {
                DeleteQuietly(temporary);
                DeleteQuietly(databaseTemporary);
                var detail = Describe(error);
                state.Update(s =>
                {
                    s.LastError = BackupErrors.Failed;
                    s.LastErrorStep = step;
                    s.LastErrorDetail = detail;
                });
                return new BackupOutcome(false, false, false, BackupErrors.Failed);
            }

            state.Update(s =>
            {
                s.LastLocalUtc = now;
                if (s.LastError == BackupErrors.Failed)
                {
                    s.LastError = string.Empty;
                    s.LastErrorStep = string.Empty;
                    s.LastErrorDetail = string.Empty;
                }

                s.History.RemoveAll(d => d < now.AddDays(-BackupHeatmap.HistoryDays));
                s.History.Add(now);
            });
            PruneLocal();
            (bool Done, string Error) cloud;
            try
            {
                if (upload)
                {
                    stages?.Report(BackupStage.Uploading);
                }

                cloud = await UploadCoreAsync(finalPath, name, cancellationToken, progress is null ? null : new Inline(p => progress.Report(checkEnd + (p * (1 - checkEnd)))));
            }
            catch (OperationCanceledException)
            {
                // Cancelled during the upload: the verified local copy stays and the upload is retried later.
                cloud = (false, string.Empty);
            }

            PruneLocal();
            progress?.Report(1);
            RecordDuration(name, now, Stopwatch.GetElapsedTime(started), add: false);
            return new BackupOutcome(true, upload, cloud.Done, cloud.Error);
        }
        finally
        {
            _busy.Release();
        }
    }

    /// <summary>True when the owner turned the catalog on in Store settings and Drive is connected. Independent of backups: it has its own schedule.</summary>
    public bool CatalogActive => catalog is not null && drive.IsConnected && state.Load().CatalogEnabled;

    /// <summary>True when the catalog's own schedule says it is time (or a problem is waiting to be retried). Manual catalogs are never due.</summary>
    public bool CatalogDue
    {
        get
        {
            var current = state.Load();
            return CatalogActive && CatalogScheduleRules.IsDue(current.LastCatalogUtc, !string.IsNullOrEmpty(current.CatalogError), current.CatalogSchedule, clock.GetUtcNow().UtcDateTime);
        }
    }

    /// <summary>
    /// Brings the Google Drive product catalog up to date (docs/features/catalog.md). One run at a time. A problem is remembered for the screen and
    /// never touches backups.
    /// </summary>
    public async Task<CatalogResult?> SyncCatalogAsync(CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        if (catalog is null || !drive.IsConnected)
        {
            return null;
        }

        await _catalogBusy.WaitAsync(cancellationToken);
        try
        {
            var result = await catalog.SyncAsync(cancellationToken, progress);
            var now = clock.GetUtcNow().UtcDateTime;
            state.Update(s =>
            {
                s.CatalogError = result.Error;
                if (result.Succeeded)
                {
                    s.LastCatalogUtc = now;
                    s.CatalogProducts = result.Products;
                }
            });
            return result;
        }
        finally
        {
            _catalogBusy.Release();
        }
    }

    /// <summary>Uploads the newest local backup that is not on Drive yet (after being offline). Does nothing when not connected or nothing is waiting.</summary>
    public async Task<BackupOutcome?> UploadPendingAsync(CancellationToken cancellationToken)
    {
        if (!CloudActive)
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
            PruneLocal();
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
    /// derived from <paramref name="recoveryKey"/> when the backup came from another computer), checks it, saves a safety copy of the current data, and hands
    /// the verified file to the database for the next start. The caller then restarts the app. All of the work runs off the calling (UI) thread.
    /// Cancelling before the last step discards everything made so far: the live data is never touched.
    /// </summary>
    /// <param name="progress">Receives the step and the overall progress (0 to 1).</param>
    /// <exception cref="BackupException">The backup cannot be opened with the key, is damaged, or comes from a newer estoq.</exception>
    /// <exception cref="OperationCanceledException">The restore was cancelled; nothing was changed.</exception>
    public async Task RestoreAsync(BackupEntry entry, string? recoveryKey, CancellationToken cancellationToken, IProgress<RestoreProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!keys.Exists)
        {
            throw new InvalidOperationException("The backup key has not been created yet.");
        }

        void Report(RestoreStage stage, double fraction) => progress?.Report(new RestoreProgress(stage, Math.Clamp(fraction, 0d, 1d)));

        Report(RestoreStage.Preparing, 0);
        await _busy.WaitAsync(cancellationToken);
        string? downloaded = null;
        string? safety = null;
        var staging = false;
        try
        {
            // Deriving the key (PBKDF2) is slow on purpose, so it never runs on the UI thread.
            var (salt, key) = await Task.Run(() =>
            {
                var s = entry.SaltBase64 is { Length: > 0 } text ? Convert.FromBase64String(text) : keys.ReadSalt();
                return (s, keys.KeyFor(s, recoveryKey));
            }, cancellationToken);

            // Progress plan: [download 0 to 20 %, from Drive only], then check and re-encrypt 60 %, safety copy 37 %, then the restart.
            var start = 0d;
            string path;
            if (entry.IsLocal && File.Exists(Path.Combine(folder, entry.Name)))
            {
                path = Path.Combine(folder, entry.Name);
            }
            else if (entry.DriveId is { } id)
            {
                Directory.CreateDirectory(folder);
                downloaded = Path.Combine(folder, "download-" + entry.Name + ".tmp");
                Report(RestoreStage.Downloading, 0);
                await drive.DownloadAsync(id, downloaded, cancellationToken, new InlineProgress<double>(fraction => Report(RestoreStage.Downloading, fraction * 0.2)));
                path = downloaded;
                start = 0.2;
            }
            else
            {
                throw new BackupException("The backup file is not available.");
            }

            // A wrong recovery key shows at the first page, so it fails here at once instead of after the copy and the check.
            if (!BackupBundle.IsBundle(path) && !await Task.Run(() => Persistence.EstoqDatabase.CanOpen(path, key), cancellationToken))
            {
                throw new BackupException(BackupCheck.CannotOpen);
            }

            double At(double fraction, double from, double to) => start + ((1 - start) * (from + ((to - from) * fraction)));

            staging = true;
            await Task.Run(() => StageRestoreFiles(path, key, new InlineProgress<RestoreProgress>(step =>
                Report(step.Stage, At(step.Fraction, 0, 0.6))), cancellationToken), cancellationToken);

            // The safety copy holds the database only: the pictures in use are kept as ProductImages.before-restore when the restore is swapped in.
            safety = Path.Combine(folder, "estoq-safety-" + clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + BackupFileName.Extension);
            var currentKey = keys.ReadKey();
            var safetyPath = safety;
            await Task.Run(() => source.BackupTo(safetyPath, currentKey, new InlineProgress<double>(fraction => Report(RestoreStage.SafetyCopy, At(fraction, 0.6, 0.97)))), cancellationToken);

            // The last point where Cancel still works: after this the restore is committed and the app restarts.
            cancellationToken.ThrowIfCancellationRequested();
            Report(RestoreStage.Finishing, 1);
            staging = false;
            safety = null;

            if (!salt.AsSpan().SequenceEqual(keys.ReadSalt()))
            {
                // From now on this computer's backups open with the same recovery key as the restored ones.
                keys.Adopt(recoveryKey!, salt);
            }
        }
        catch when (staging)
        {
            // Cancelled or failed part-way: take back everything this restore made. The current data was never touched.
            source.DiscardStagedRestore();
            if (imagesFolder is not null)
            {
                BackupBundle.DiscardStagedImages(imagesFolder);
            }

            if (safety is not null)
            {
                DeleteQuietly(safety);
                DeleteQuietly(SidecarPath(safety));
            }

            throw;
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
    private void StageRestoreFiles(string path, string key, IProgress<RestoreProgress>? progress = null, CancellationToken cancellationToken = default)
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
                source.StageRestore(databasePath, key, progress, cancellationToken);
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
            return await Task.Run(() => BackupVerifier.Check(path, key, checkVersion: false), cancellationToken);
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
            return await Task.Run(() => BackupVerifier.Check(path, key, checkVersion: false), cancellationToken);
        }
        finally
        {
            await stop.CancelAsync();
            await creep;
        }
    }

    private async Task<(bool Done, string Error)> UploadCoreAsync(string path, string name, CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        if (!CloudActive)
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
                s.LastErrorStep = string.Empty;
                s.LastErrorDetail = string.Empty;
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
        catch (DriveUnavailableException error)
        {
            Fail(BackupErrors.Offline, Describe(error));
            return (false, BackupErrors.Offline);
        }
        catch (DriveAuthException error)
        {
            Fail(BackupErrors.Auth, Describe(error));
            return (false, BackupErrors.Auth);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Anything else Drive or the network throws (a rejected upload, a broken response): the local copy is safe, say what happened.
            Fail(BackupErrors.UploadFailed, Describe(error));
            return (false, BackupErrors.UploadFailed);
        }

        void Fail(string code, string detail) => state.Update(s =>
        {
            s.LastError = code;
            s.LastErrorStep = string.Empty;
            s.LastErrorDetail = detail;
        });
    }

    /// <summary>A short technical reason for a failure: "disk_full" when the disk ran out of space, else the exception type and message (and its cause).</summary>
    internal static string Describe(Exception error)
    {
        for (var inner = error; inner is not null; inner = inner.InnerException)
        {
            // ERROR_HANDLE_DISK_FULL (39) and ERROR_DISK_FULL (112); SQLite reports SQLITE_FULL (13).
            if ((inner is IOException io && (io.HResult & 0xFFFF) is 39 or 112) || (inner is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 13 }))
            {
                return BackupErrors.DiskFull;
            }
        }

        var text = error.GetType().Name + ": " + error.Message;
        if (error.InnerException is { } cause)
        {
            text += " (" + cause.GetType().Name + ": " + cause.Message + ")";
        }

        return text.Length > 300 ? text[..300] : text;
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

    // Keeps the newest few. With local backups Not active, the file only waits for its upload: it goes once it is on Drive (never before, so a
    // failed or offline upload keeps its copy and is retried).
    private void PruneLocal()
    {
        var current = state.Load();
        var keep = BackupRules.Nearest(BackupRules.LocalChoices, current.LocalKeep);
        var entries = LocalEntries();
        IEnumerable<BackupEntry> remove = keep == BackupRules.NotActive
            ? entries.Where(e => current.Uploaded.Contains(e.Name, StringComparer.Ordinal))
            : BackupRules.Excess(entries, keep, e => e.CreatedUtc);
        foreach (var old in remove)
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
