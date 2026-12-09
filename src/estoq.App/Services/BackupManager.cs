using System.Diagnostics;
using System.Globalization;
using Estoq.Core.Backup;
using Estoq.Core.Catalog;
using Estoq.Core.Roles;
using Estoq.Infrastructure.Backup;
using Estoq.Infrastructure.Catalog;
using Estoq.UseCases.Auditing;
using Estoq.UseCases.Security;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;

namespace Estoq.App.Services;

/// <summary>
/// Backup and restore for the owner (docs/features/backup.md): the recovery key, the Google Drive connection, the schedule, "Back up now" and
/// restore. Owns the background schedule too. Every method that changes something is owner only and audited.
/// </summary>
public interface IBackupManager
{
    /// <summary>False when this build has no Google client id; Connect is then disabled.</summary>
    bool IsDriveConfigured { get; }

    bool IsDriveConnected { get; }

    string AccountEmail { get; }

    /// <summary>True once a recovery key has been created, which turns backups on.</summary>
    bool HasRecoveryKey { get; }

    BackupSchedule Schedule { get; }

    DateTime? LastLocalUtc { get; }

    DateTime? LastCloudUtc { get; }

    /// <summary>When each successful backup was made (UTC), for about a year.</summary>
    IReadOnlyList<DateTime> BackupHistoryUtc { get; }

    /// <summary>The subset of <see cref="BackupHistoryUtc"/> that reached Google Drive.</summary>
    IReadOnlyList<DateTime> CloudBackupHistoryUtc { get; }

    /// <summary>Empty, or one of <see cref="BackupErrors"/>.</summary>
    string LastError { get; }

    /// <summary>Where the last local backup failed: "copy", "check" or "save"; empty otherwise.</summary>
    string LastErrorStep { get; }

    /// <summary>The technical reason of the last problem, or <see cref="BackupErrors.DiskFull"/>; empty when there is none.</summary>
    string LastErrorDetail { get; }

    // Google Drive product catalog (docs/features/catalog.md). Own settings and schedule; backups do not depend on it and it does not depend on backups.

    /// <summary>The owner's catalog switch (Settings > Store). On does not mean it can run: it also needs <see cref="IsCatalogAuthenticated"/>.</summary>
    bool CatalogEnabled { get; }

    /// <summary>True while Google is connected and the owner approved the catalog permission (Drive files estoq creates itself).</summary>
    bool IsCatalogAuthenticated { get; }

    /// <summary>"In stock only": leave out what has no stock.</summary>
    bool CatalogInStockOnly { get; }

    /// <summary>The optional folder levels from top to bottom, each on or off. The product folder is always last.</summary>
    IReadOnlyList<CatalogLevelSetting> CatalogLevels { get; }

    /// <summary>When the catalog was last brought up to date, and how many products it held then.</summary>
    DateTime? LastCatalogUtc { get; }

    int CatalogProducts { get; }

    /// <summary>Empty, or one of <see cref="CatalogErrors"/>.</summary>
    string CatalogError { get; }

    /// <summary>Turns the catalog on or off (owner only, audited). Turning it on builds it in the background when authenticated; turning it off leaves the folder on Drive as it is.</summary>
    void SetCatalogEnabled(bool enabled);

    /// <summary>
    /// Signs in with Google in the browser and asks for the catalog permission (owner only). This also connects Google Drive for backups when it was not connected.
    /// Returns false when the permission was not given. Builds the catalog in the background when it is on.
    /// </summary>
    Task<bool> AuthenticateCatalogAsync();

    /// <summary>Saves "In stock only" and the folder levels (owner only, audited) and rebuilds the catalog in the background when it is on.</summary>
    void SetCatalogOptions(bool inStockOnly, IReadOnlyList<CatalogLevelSetting> levels);

    /// <summary>How often the catalog updates by itself (own schedule, separate from backups).</summary>
    CatalogSchedule CatalogSchedule { get; }

    void SetCatalogSchedule(CatalogSchedule schedule);

    /// <summary>Updates the catalog now instead of waiting for the schedule.</summary>
    Task UpdateCatalogNowAsync(IProgress<double>? progress = null);

    event EventHandler? Changed;

    /// <summary>Creates the recovery key (new random key; backups from now on are encrypted with a key derived from it) and returns it to be shown once.</summary>
    string CreateRecoveryKey();

    void SetSchedule(BackupSchedule schedule);

    /// <summary>The on/off switch: false stops automatic backups and their notices. Existing backups stay and can still be restored.</summary>
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);

    /// <summary>How many backups are kept on this computer and on Google Drive.</summary>
    int LocalKeep { get; }

    int CloudKeep { get; }

    /// <summary>Changes how many backups are kept. Older ones beyond the new number are removed after the next backup, not at once.</summary>
    void SetRetention(int localKeep, int cloudKeep);

    Task ConnectAsync();

    void Disconnect();

    /// <param name="progress">Receives 0 to 1 while the backup runs.</param>
    /// <param name="stages">Receives the step the backup is on.</param>
    /// <param name="cancellationToken">Cancelling before the copy is saved throws <see cref="OperationCanceledException"/> and keeps nothing; during the upload the local copy is kept.</param>
    Task<BackupOutcome> BackUpNowAsync(IProgress<double>? progress = null, IProgress<BackupStage>? stages = null, CancellationToken cancellationToken = default);

    Task<BackupListing> ListAsync();

    /// <summary>Stages the restore and restarts estoq. Needs the owner's code, and the recovery key when the backup came from another computer.</summary>
    /// <exception cref="PermissionDeniedException">The code is not the owner's.</exception>
    /// <exception cref="BackupException">The backup cannot be opened or is damaged.</exception>
    /// <param name="progress">Receives the step and the overall progress (0 to 1).</param>
    /// <param name="cancellationToken">Cancelling before the last step leaves the current data untouched and throws <see cref="OperationCanceledException"/>.</param>
    Task RestoreAsync(BackupEntry entry, string? recoveryKey, string ownerCode, IProgress<RestoreProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Checks the owner's code on its own, so a wrong code is reported before the restore starts. Counts towards the wrong-code lock.</summary>
    /// <exception cref="PermissionDeniedException">The code is not the owner's.</exception>
    void AuthorizeRestore(string ownerCode);

    /// <summary>Removes the backup from this computer and from Google Drive (owner only).</summary>
    /// <exception cref="DriveUnavailableException">The copy on Google Drive could not be removed because it cannot be reached.</exception>
    Task DeleteBackupAsync(BackupEntry entry);

    /// <summary>Starts the background schedule. Call once, on the UI thread, at start-up.</summary>
    void Start();
}

public sealed class BackupManager(
    BackupService service,
    IBackupKeyStore keys,
    BackupStateStore state,
    IDriveStorage drive,
    ICatalogDriveStorage catalogDrive,
    ActionGuard guard,
    IActorProvider actors,
    IAuditWriter audit,
    IApprovalVerifier approvals,
    INotificationService notifications) : IBackupManager
{
    private const int CodeAttempts = 5;
    private static readonly TimeSpan CodeLock = TimeSpan.FromMinutes(1);

    private DispatcherQueue? _ui;
    private int _wrongCodes;
    private DateTime _lockedUntilUtc;

    public bool IsDriveConfigured => drive.IsConfigured;

    public bool IsDriveConnected => drive.IsConnected;

    public string AccountEmail => drive.AccountEmail ?? string.Empty;

    public bool HasRecoveryKey => keys.Exists;

    public BackupSchedule Schedule => state.Load().Schedule;

    public DateTime? LastLocalUtc => state.Load().LastLocalUtc;

    public DateTime? LastCloudUtc => state.Load().LastCloudUtc;

    public IReadOnlyList<DateTime> BackupHistoryUtc => [.. state.Load().History];

    public IReadOnlyList<DateTime> CloudBackupHistoryUtc => [.. state.Load().CloudHistory];

    public string LastError => state.Load().LastError;

    public string LastErrorStep => state.Load().LastErrorStep;

    public string LastErrorDetail => state.Load().LastErrorDetail;

    public event EventHandler? Changed;

    public string CreateRecoveryKey()
    {
        guard.Require(actors.Current, Permission.SettingsData);
        var key = RecoveryKey.Generate();
        keys.Establish(key);
        state.Update(s => s.EnabledUtc ??= DateTime.UtcNow);
        Record(AuditEvents.BackupKeyCreated, "backup", "recovery_key", null, null);
        RaiseChanged();
        return key;
    }

    public bool IsEnabled => state.Load().Enabled;

    public void SetEnabled(bool enabled)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        if (state.Load().Enabled == enabled)
        {
            return;
        }

        state.Update(s => s.Enabled = enabled);
        Record(AuditEvents.BackupEnabledChanged, "backup", "enabled", (!enabled).ToString(), enabled.ToString());
        RaiseChanged();
    }

    public bool CatalogEnabled => state.Load().CatalogEnabled;

    public bool IsCatalogAuthenticated => catalogDrive.IsConnected && catalogDrive.HasCatalogAccess;

    public bool CatalogInStockOnly => state.Load().CatalogInStockOnly;

    public IReadOnlyList<CatalogLevelSetting> CatalogLevels => CatalogSettingsMapper.Levels(state.Load());

    public DateTime? LastCatalogUtc => state.Load().LastCatalogUtc;

    public int CatalogProducts => state.Load().CatalogProducts;

    public string CatalogError => state.Load().CatalogError;

    public void SetCatalogEnabled(bool enabled)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        if (state.Load().CatalogEnabled == enabled)
        {
            return;
        }

        state.Update(s =>
        {
            s.CatalogEnabled = enabled;
            if (enabled)
            {
                s.CatalogError = string.Empty;
            }
        });
        Record(AuditEvents.CatalogEnabledChanged, "catalog", "enabled", (!enabled).ToString(), enabled.ToString());
        RaiseChanged();
        if (enabled)
        {
            SyncCatalogInBackground();
        }
    }

    public async Task<bool> AuthenticateCatalogAsync()
    {
        guard.Require(actors.Current, Permission.SettingsData);
        var wasConnected = catalogDrive.IsConnected;
        await catalogDrive.GrantCatalogAccessAsync(OpenBrowser, CancellationToken.None);
        if (!catalogDrive.HasCatalogAccess)
        {
            // The owner signed in but did not tick the Drive file permission.
            return false;
        }

        if (!wasConnected)
        {
            Record(AuditEvents.DriveConnected, "backup", "google_drive", null, null);
        }

        state.Update(s => s.CatalogError = string.Empty);
        RaiseChanged();
        SyncCatalogInBackground();
        return true;
    }

    public void SetCatalogOptions(bool inStockOnly, IReadOnlyList<CatalogLevelSetting> levels)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        var before = state.Load();
        var oldStock = before.CatalogInStockOnly;
        var oldLevels = DescribeLevels(CatalogSettingsMapper.Levels(before));
        var newLevels = DescribeLevels(levels);
        if (oldStock == inStockOnly && oldLevels == newLevels)
        {
            return;
        }

        state.Update(s =>
        {
            s.CatalogInStockOnly = inStockOnly;
            CatalogSettingsMapper.Apply(s, levels);
        });
        if (oldStock != inStockOnly)
        {
            Record(AuditEvents.CatalogOptionsChanged, "catalog", "in_stock_only", oldStock.ToString(), inStockOnly.ToString());
        }

        if (oldLevels != newLevels)
        {
            Record(AuditEvents.CatalogOptionsChanged, "catalog", "folder_levels", oldLevels, newLevels);
        }

        RaiseChanged();
        SyncCatalogInBackground();
    }

    public CatalogSchedule CatalogSchedule => state.Load().CatalogSchedule;

    public void SetCatalogSchedule(CatalogSchedule schedule)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        var old = state.Load().CatalogSchedule;
        if (old == schedule)
        {
            return;
        }

        state.Update(s => s.CatalogSchedule = schedule);
        Record(AuditEvents.CatalogScheduleChanged, "catalog", "schedule", old.ToString(), schedule.ToString());
        RaiseChanged();
    }

    public async Task UpdateCatalogNowAsync(IProgress<double>? progress = null)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        _ = await service.SyncCatalogAsync(CancellationToken.None, progress);
        RaiseChanged();
    }

    private static string DescribeLevels(IReadOnlyList<CatalogLevelSetting> levels) =>
        string.Join(" > ", levels.Select(l => l.IsOn ? l.Level.ToString() : l.Level + " (off)"));

    // Build it now instead of waiting for the daily run, but in the background: the owner is looking at the switch, not at a progress bar.
    private void SyncCatalogInBackground()
    {
        if (!service.CatalogActive)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                _ = await service.SyncCatalogAsync(CancellationToken.None);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Debug.WriteLine($"Catalog sync failed: {error.GetType().Name}");
            }

            RaiseChanged();
        });
    }

    public int LocalKeep => BackupRules.Nearest(BackupRules.LocalChoices, state.Load().LocalKeep);

    public int CloudKeep => BackupRules.Nearest(BackupRules.CloudChoices, state.Load().CloudKeep);

    public void SetRetention(int localKeep, int cloudKeep)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        var newLocal = BackupRules.Nearest(BackupRules.LocalChoices, localKeep);
        var newCloud = BackupRules.Nearest(BackupRules.CloudChoices, cloudKeep);
        var (oldLocal, oldCloud) = (LocalKeep, CloudKeep);
        if (oldLocal == newLocal && oldCloud == newCloud)
        {
            return;
        }

        state.Update(s =>
        {
            s.LocalKeep = newLocal;
            s.CloudKeep = newCloud;
        });
        if (oldLocal != newLocal)
        {
            Record(AuditEvents.BackupRetentionChanged, "backup", "local_keep", oldLocal.ToString(CultureInfo.InvariantCulture), newLocal.ToString(CultureInfo.InvariantCulture));
        }

        if (oldCloud != newCloud)
        {
            Record(AuditEvents.BackupRetentionChanged, "backup", "cloud_keep", oldCloud.ToString(CultureInfo.InvariantCulture), newCloud.ToString(CultureInfo.InvariantCulture));
        }

        RaiseChanged();
    }

    public void SetSchedule(BackupSchedule schedule)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        var old = state.Load().Schedule;
        if (old == schedule)
        {
            return;
        }

        state.Update(s => s.Schedule = schedule);
        Record(AuditEvents.BackupScheduleChanged, "backup", "schedule", old.ToString(), schedule.ToString());
        RaiseChanged();
    }

    public async Task ConnectAsync()
    {
        guard.Require(actors.Current, Permission.SettingsData);
        await drive.ConnectAsync(OpenBrowser, CancellationToken.None);
        Record(AuditEvents.DriveConnected, "backup", "google_drive", null, null);
        state.Update(s =>
        {
            s.LastError = string.Empty;
            s.LastErrorStep = string.Empty;
            s.LastErrorDetail = string.Empty;
        });
        RaiseChanged();

        // The first upload goes out right away when a local backup already exists, but in the background: the sign-in is done, so the caller (and its
        // "Waiting for Google sign-in" notice) must not wait for a possibly large upload.
        _ = Task.Run(async () =>
        {
            try
            {
                _ = await service.UploadPendingAsync(CancellationToken.None);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Debug.WriteLine($"First upload failed: {error.GetType().Name}");
            }

            RaiseChanged();
        });
    }

    public void Disconnect()
    {
        guard.Require(actors.Current, Permission.SettingsData);
        drive.Disconnect();
        state.Update(s => s.LastError = string.Empty);
        Record(AuditEvents.DriveDisconnected, "backup", "google_drive", null, null);
        RaiseChanged();
    }

    public async Task<BackupOutcome> BackUpNowAsync(IProgress<double>? progress = null, IProgress<BackupStage>? stages = null, CancellationToken cancellationToken = default)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        var outcome = await service.RunAsync(cancellationToken, progress, stages);
        RaiseChanged();
        return outcome;
    }

    public async Task<BackupListing> ListAsync()
    {
        guard.Require(actors.Current, Permission.SettingsData);
        return await service.ListAsync(CancellationToken.None);
    }

    public void AuthorizeRestore(string ownerCode)
    {
        var actor = actors.Current;
        guard.Require(actor, Permission.SettingsData);
        VerifyOwnerCode(ownerCode, actor);
    }

    public async Task RestoreAsync(BackupEntry entry, string? recoveryKey, string ownerCode, IProgress<RestoreProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        AuthorizeRestore(ownerCode);

        await service.RestoreAsync(entry, recoveryKey, cancellationToken, progress);
        Record(AuditEvents.BackupRestored, "backup", entry.Name, null, entry.CreatedUtc.ToString("o", CultureInfo.InvariantCulture));
        RestartApp();
    }

    public async Task DeleteBackupAsync(BackupEntry entry)
    {
        guard.Require(actors.Current, Permission.SettingsData);
        await service.DeleteAsync(entry, CancellationToken.None);
        Record(AuditEvents.BackupDeleted, "backup", entry.Name, null, entry.CreatedUtc.ToString("o", CultureInfo.InvariantCulture));
        RaiseChanged();
    }

    public void Start()
    {
        _ui = DispatcherQueue.GetForCurrentThread();
        _ = Task.Run(RunScheduleAsync);
    }

    private void VerifyOwnerCode(string code, Actor actor)
    {
        if (DateTime.UtcNow < _lockedUntilUtc)
        {
            throw new PermissionDeniedException(AuthorizationError.ApprovalLocked);
        }

        var approver = approvals.Verify(code);
        if (approver is null || approver.Role != UserRole.Owner)
        {
            if (++_wrongCodes >= CodeAttempts)
            {
                _wrongCodes = 0;
                _lockedUntilUtc = DateTime.UtcNow + CodeLock;
            }

            audit.Write([new AuditEvent(AuditEvents.BackupRestoreDenied, "backup", "restore", null, null, "wrong code", actor.UserId, null, DateTime.UtcNow)]);
            throw new PermissionDeniedException(AuthorizationError.ApprovalInvalid);
        }

        _wrongCodes = 0;
    }

    // Runs for as long as the app is open: a first look after 30 seconds, then every 10 minutes.
    private async Task RunScheduleAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(30));
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        do
        {
            try
            {
                await TickAsync();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // The schedule must never take the app down; the next tick tries again.
                Debug.WriteLine($"Backup tick failed: {error.GetType().Name}");
            }

            // The catalog has its own schedule: it runs whether or not backups are on.
            try
            {
                if (service.CatalogDue)
                {
                    _ = await service.SyncCatalogAsync(CancellationToken.None);
                    RaiseChanged();
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Debug.WriteLine($"Catalog tick failed: {error.GetType().Name}");
            }
        }
        while (await timer.WaitForNextTickAsync());
    }

    private async Task TickAsync()
    {
        if (!keys.Exists || !state.Load().Enabled)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var current = state.Load();
        if (!service.LocalActive && !service.CloudActive)
        {
            return;
        }

        if (BackupRules.IsDue(current.LastLocalUtc, current.Schedule, now))
        {
            var outcome = await service.RunAsync(CancellationToken.None);
            if ((!outcome.LocalDone || outcome.Error == BackupErrors.Auth) && (current.FailedNoticeUtc is null || now - current.FailedNoticeUtc.Value >= TimeSpan.FromDays(1)))
            {
                state.Update(s => s.FailedNoticeUtc = now);
                Notify(NotificationKind.BackupFailed, [], []);
            }
        }
        else if (service.CloudActive)
        {
            _ = await service.UploadPendingAsync(CancellationToken.None);
        }

        current = state.Load();
        var last = service.CloudActive ? current.LastCloudUtc : current.LastLocalUtc;
        var enabled = current.EnabledUtc ?? now;
        if (BackupRules.IsStale(last, enabled, current.Schedule, now) && (current.StaleNoticeUtc is null || now - current.StaleNoticeUtc.Value >= TimeSpan.FromDays(1)))
        {
            state.Update(s => s.StaleNoticeUtc = now);
            Notify(NotificationKind.BackupStale, [BackupRules.DaysSince(last, enabled, now).ToString(CultureInfo.InvariantCulture)], []);
        }

        RaiseChanged();
    }

    private void Notify(NotificationKind kind, IReadOnlyList<string> title, IReadOnlyList<string> detail) =>
        OnUi(() => notifications.Add(new AppNotification(Guid.NewGuid().ToString("N")[..12], kind, title, detail, DateTimeOffset.Now, false)));

    private void RaiseChanged() => OnUi(() => Changed?.Invoke(this, EventArgs.Empty));

    private void OnUi(Action action)
    {
        if (_ui is null || _ui.HasThreadAccess)
        {
            action();
        }
        else
        {
            _ = _ui.TryEnqueue(() => action());
        }
    }

    private void Record(string eventType, string entity, string key, string? oldValue, string? newValue) =>
        audit.Write([new AuditEvent(eventType, entity, key, null, oldValue, newValue, actors.Current.UserId, null, DateTime.UtcNow)]);

    private static void OpenBrowser(Uri address) =>
        Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose();

    // The staged restore is swapped in at start-up, so the app restarts now; if it cannot restart itself it closes and asks to be opened again.
    private static void RestartApp()
    {
        _ = AppInstance.Restart(string.Empty);
        Microsoft.UI.Xaml.Application.Current.Exit();
    }
}
