using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Backup;
using Estoq.Core.Feedback;
using Estoq.Infrastructure.Backup;
using Estoq.UseCases.Security;

namespace Estoq.App.ViewModels.Settings;

/// <summary>One backup in the list of Settings > Data: when it was made, how big it is and where it is kept.</summary>
public sealed class BackupRowViewModel(BackupEntry entry, string dateText, string sizeText, string durationText, string locationText, bool isAlternate)
{
    public BackupEntry Entry { get; } = entry;

    public string DateText { get; } = dateText;

    public string SizeText { get; } = sizeText;

    public string DurationText { get; } = durationText;

    public string LocationText { get; } = locationText;

    public bool IsAlternateRow { get; } = isAlternate;
}

/// <summary>One square of the backup heat map.</summary>
public sealed class HeatCellViewModel(HeatmapCell cell, string tooltip)
{
    public string Tooltip { get; } = tooltip;

    public bool IsBlank { get; } = !cell.IsInRange;

    public bool IsNone { get; } = cell.IsInRange && cell.Kind == 0;

    /// <summary>Backed up on this computer only (offline, or not uploaded yet).</summary>
    public bool IsLocalOnly { get; } = cell.IsInRange && cell.Kind == 1;

    /// <summary>At least one copy of that day's backup is on Google Drive.</summary>
    public bool IsOnDrive { get; } = cell.IsInRange && cell.Kind == 2;
}

/// <summary>
/// Settings > Data (owner only; docs/features/backup.md): the recovery key, the Google Drive connection, the schedule, "Back up now", the list of backups
/// and restore. Everything here applies at once (nothing waits for Save changes). The recovery key is shown once and never kept by this view model
/// beyond that.
/// </summary>
public sealed partial class DataSettingsViewModel : ObservableObject
{
    private readonly IBackupManager _backup;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _format;
    private readonly IClipboardService _clipboard;
    private readonly IRecoveryKeyPrinter _printer;
    private bool _loading;

    public DataSettingsViewModel(
        IBackupManager backup, ILocalizer localizer, IDisplayFormat format, IClipboardService clipboard, IRecoveryKeyPrinter printer)
    {
        _backup = backup;
        _localizer = localizer;
        _format = format;
        _clipboard = clipboard;
        _printer = printer;
        _backup.Changed += (_, _) => Refresh();
        _localizer.LanguageChanged += (_, _) => Refresh();
        _format.Changed += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<BackupRowViewModel> Rows { get; } = [];

    public bool HasNoRows => Rows.Count == 0;

    // Heat map of the days backed up ------------------------------------------------------------------------------

    /// <summary>The squares, week after week, seven per week (a vertical wrap grid lays them out as columns).</summary>
    public ObservableCollection<HeatCellViewModel> HeatCells { get; } = [];

    /// <summary>The month names above the squares: each name with how many week columns it spans (a first entry with an empty name covers the weeks before the first month start).</summary>
    public List<(string Name, int Weeks)> HeatMonthSpans { get; } = [];

    /// <summary>The seven row labels, starting with the first day of the week; every second one is blank so they fit small squares.</summary>
    public ObservableCollection<string> HeatWeekdays { get; } = [];

    [ObservableProperty]
    public partial string HeatSummary { get; set; } = string.Empty;

    /// <summary>Raised after the squares were rebuilt, so the view can lay the month names out again.</summary>
    public event EventHandler? HeatmapChanged;

    private void BuildHeatmap()
    {
        const int days = BackupHeatmap.YearRangeDays;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var first = _format.Current.FirstDay;
        var history = _backup.BackupHistoryUtc.Select(utc => DateOnly.FromDateTime(AppDatabase.Local(utc)));
        var cloud = _backup.CloudBackupHistoryUtc.Select(utc => DateOnly.FromDateTime(AppDatabase.Local(utc)));
        var grid = BackupHeatmap.Build(history, cloud, today, days, first);

        HeatCells.Clear();
        HeatMonthSpans.Clear();
        HeatWeekdays.Clear();
        var lastMonth = -1;
        foreach (var week in grid.Weeks)
        {
            var label = string.Empty;
            var firstInRange = week.FirstOrDefault(c => c.IsInRange);
            if (firstInRange.IsInRange)
            {
                var anchor = week.FirstOrDefault(c => c.IsInRange && c.Date.Day <= 7, firstInRange);
                if (anchor.Date.Month != lastMonth)
                {
                    lastMonth = anchor.Date.Month;
                    label = _localizer["Heat_Month" + lastMonth.ToString(CultureInfo.InvariantCulture)];
                }
            }

            if (label.Length > 0 || HeatMonthSpans.Count == 0)
            {
                HeatMonthSpans.Add((label, 1));
            }
            else
            {
                var last = HeatMonthSpans[^1];
                HeatMonthSpans[^1] = (last.Name, last.Weeks + 1);
            }

            foreach (var cell in week)
            {
                var tip = cell.IsInRange
                    ? _localizer.Format(
                        cell.Kind == 0 ? "Settings_DataHeatNone" : cell.Kind == 2 ? "Settings_DataHeatDrive" : "Settings_DataHeatLocal",
                        _format.Date(cell.Date), cell.Count)
                    : string.Empty;
                HeatCells.Add(new HeatCellViewModel(cell, tip));
            }
        }

        for (var i = 0; i < 7; i++)
        {
            HeatWeekdays.Add(i % 2 == 0 ? _localizer["Heat_Day" + (((int)first + i) % 7).ToString(CultureInfo.InvariantCulture)] : string.Empty);
        }

        HeatSummary = _localizer.Format("Settings_DataHeatSummary", grid.BackedUpDays, grid.Days);
        HeatmapChanged?.Invoke(this, EventArgs.Empty);
    }

    // Recovery key ------------------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial bool HasRecoveryKey { get; set; }

    public bool NoRecoveryKey => !HasRecoveryKey;

    [ObservableProperty]
    public partial bool IsKeyShown { get; set; }

    [ObservableProperty]
    public partial string ShownKey { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsKeyCopied { get; set; }

    public string CopyText => _localizer[IsKeyCopied ? "Common_Copied" : "Common_Copy"];

    [ObservableProperty]
    public partial string PrintMessage { get; set; } = string.Empty;

    // Google Drive ------------------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial bool IsDriveConfigured { get; set; }

    public bool NotConfigured => !IsDriveConfigured;

    [ObservableProperty]
    public partial bool IsDriveConnected { get; set; }

    public bool IsDriveDisconnected => !IsDriveConnected;

    /// <summary>Connect needs a build with a Google client id and a recovery key (backups must exist before they can be uploaded).</summary>
    public bool CanConnect => IsDriveConfigured && HasRecoveryKey && !IsDriveConnected;

    [ObservableProperty]
    public partial string DriveStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConnectError { get; set; } = string.Empty;

    // Schedule and status -----------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial int ScheduleIndex { get; set; }

    /// <summary>The on/off switch at the top right. Off disables every setting below it, and backups stop until it is turned on again.</summary>
    [ObservableProperty]
    public partial bool BackupsOn { get; set; } = true;

    partial void OnBackupsOnChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            _backup.SetEnabled(value);
            UserFeedback.Success(value ? "Toast_BackupsOn" : "Toast_BackupsOff");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }
    }

    /// <summary>What the "keep on this computer" and "keep on Google Drive" lists offer, as text ("7 backups").</summary>
    public ObservableCollection<string> LocalKeepChoices { get; } = [];

    public ObservableCollection<string> CloudKeepChoices { get; } = [];

    [ObservableProperty]
    public partial int LocalKeepIndex { get; set; }

    [ObservableProperty]
    public partial int CloudKeepIndex { get; set; }

    partial void OnLocalKeepIndexChanged(int value) => SaveRetention();

    partial void OnCloudKeepIndexChanged(int value) => SaveRetention();

    private void SaveRetention()
    {
        if (_loading || LocalKeepIndex < 0 || CloudKeepIndex < 0)
        {
            return;
        }

        try
        {
            // While Drive is not connected the online list only shows "Not active"; the stored choice is kept for when it connects again.
            var cloud = IsDriveConnected ? BackupRules.CloudChoices[CloudKeepIndex] : _backup.CloudKeep;
            _backup.SetRetention(BackupRules.LocalChoices[LocalKeepIndex], cloud);
            UserFeedback.Success("Toast_BackupRetentionSaved");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }
    }

    private void FillKeepChoices()
    {
        LocalKeepChoices.Clear();
        foreach (var n in BackupRules.LocalChoices)
        {
            LocalKeepChoices.Add(KeepText(n));
        }

        CloudKeepChoices.Clear();
        foreach (var n in BackupRules.CloudChoices)
        {
            CloudKeepChoices.Add(KeepText(n));
        }
    }

    private string KeepText(int count) => count == BackupRules.NotActive ? _localizer["Settings_DataNotActive"] : _localizer.Format("Settings_DataKeepCount", count);

    [ObservableProperty]
    public partial string LastBackupText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProblemText { get; set; } = string.Empty;

    public bool HasProblem => ProblemText.Length > 0;

    [ObservableProperty]
    public partial string ListNote { get; set; } = string.Empty;

    // Delete ------------------------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial BackupRowViewModel? PendingDelete { get; set; }

    public bool IsDeleting => PendingDelete is not null;

    [ObservableProperty]
    public partial string DeleteTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DeleteWarning { get; set; } = string.Empty;

    // Restore -----------------------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial BackupRowViewModel? Pending { get; set; }

    public bool IsRestoring => Pending is not null;

    [ObservableProperty]
    public partial string RestoreTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RecoveryKeyInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OwnerCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RestoreError { get; set; } = string.Empty;

    public bool HasRestoreError => RestoreError.Length > 0;

    // While a restore runs the dialog shrinks into a progress pop-up: what is being restored, the step, a bar and Cancel.
    [ObservableProperty]
    public partial bool IsRestoreRunning { get; set; }

    public bool IsRestoreForm => !IsRestoreRunning;

    /// <summary>Overall progress of the running restore, 0 to 100. Never goes backwards.</summary>
    [ObservableProperty]
    public partial double RestorePercent { get; set; }

    public string RestorePercentText => RestorePercent.ToString("0", CultureInfo.CurrentCulture) + " %";

    [ObservableProperty]
    public partial string RestoreStageText { get; set; } = string.Empty;

    /// <summary>Which backup is being restored: date, size and where it is kept.</summary>
    [ObservableProperty]
    public partial string RestoreSummaryText { get; set; } = string.Empty;

    /// <summary>False once the restore is committed (the app is about to restart) or cancelling has begun.</summary>
    [ObservableProperty]
    public partial bool CanCancelRestore { get; set; }

    private CancellationTokenSource? _restoreCancel;

    partial void OnIsRestoreRunningChanged(bool value) => OnPropertyChanged(nameof(IsRestoreForm));

    partial void OnRestorePercentChanged(double value) => OnPropertyChanged(nameof(RestorePercentText));

    partial void OnHasRecoveryKeyChanged(bool value)
    {
        OnPropertyChanged(nameof(NoRecoveryKey));
        OnPropertyChanged(nameof(CanConnect));
    }

    partial void OnIsDriveConfiguredChanged(bool value)
    {
        OnPropertyChanged(nameof(NotConfigured));
        OnPropertyChanged(nameof(CanConnect));
    }

    partial void OnIsDriveConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDriveDisconnected));
        OnPropertyChanged(nameof(CanConnect));
    }

    partial void OnIsKeyCopiedChanged(bool value) => OnPropertyChanged(nameof(CopyText));

    partial void OnProblemTextChanged(string value) => OnPropertyChanged(nameof(HasProblem));

    partial void OnPendingChanged(BackupRowViewModel? value) => OnPropertyChanged(nameof(IsRestoring));

    partial void OnPendingDeleteChanged(BackupRowViewModel? value) => OnPropertyChanged(nameof(IsDeleting));

    partial void OnRestoreErrorChanged(string value) => OnPropertyChanged(nameof(HasRestoreError));

    partial void OnScheduleIndexChanged(int value)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            _backup.SetSchedule((BackupSchedule)Math.Clamp(value, 0, 2));
            UserFeedback.Success("Toast_BackupScheduleSaved");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }
    }

    /// <summary>Called each time the pop-up opens: fresh state.</summary>
    public void Reset()
    {
        ClearRestore();
        ClearKey();
        ConnectError = string.Empty;
        Refresh();
    }

    /// <summary>The Data section was selected: reads the list of backups (this asks Google Drive, so it waits until the owner looks).</summary>
    public void OnShown() => _ = LoadListAsync();

    /// <summary>Sign-out: the key and any typed code must not stay on screen.</summary>
    public void ClearForSignOut()
    {
        ClearRestore();
        ClearKey();
    }

    private void Refresh()
    {
        _loading = true;
        try
        {
            HasRecoveryKey = _backup.HasRecoveryKey;
            IsDriveConfigured = _backup.IsDriveConfigured;
            IsDriveConnected = _backup.IsDriveConnected;
            BackupsOn = _backup.IsEnabled;
            ScheduleIndex = (int)_backup.Schedule;
            FillKeepChoices();
            LocalKeepIndex = BackupRules.LocalChoices.ToList().IndexOf(_backup.LocalKeep);
            CloudKeepIndex = IsDriveConnected ? BackupRules.CloudChoices.ToList().IndexOf(_backup.CloudKeep) : 0;
        }
        finally
        {
            _loading = false;
        }

        DriveStatusText = IsDriveConnected
            ? (_backup.AccountEmail.Length > 0 ? _localizer.Format("Settings_DataConnectedAs", _backup.AccountEmail) : _localizer["Settings_DataConnected"])
            : _localizer["Settings_DataNotConnected"];

        var cloud = _backup.LastCloudUtc;
        var local = _backup.LastLocalUtc;
        LastBackupText = (cloud, local) switch
        {
            (not null, _) when IsDriveConnected => _localizer.Format("Settings_DataLastCloud", Stamp(cloud.Value)),
            (_, not null) => _localizer.Format("Settings_DataLastLocal", Stamp(local.Value)),
            _ => _localizer["Settings_DataNever"],
        };

        BuildHeatmap();

        ProblemText = DescribeProblem();
    }

    // Says what went wrong and, when known, where and why (the technical reason is kept from the failed run), so a failure can be understood and fixed.
    private string DescribeProblem()
    {
        var detail = _backup.LastErrorDetail;
        var disk = detail == BackupErrors.DiskFull;
        switch (_backup.LastError)
        {
            case BackupErrors.Offline:
                return Append(_localizer["Settings_DataProblemOffline"], detail);
            case BackupErrors.Auth:
                return Append(_localizer["Settings_DataProblemAuth"], detail);
            case BackupErrors.UploadFailed:
                return _localizer.Format("Settings_DataProblemUpload", detail);
            case BackupErrors.Failed:
                if (disk)
                {
                    return _localizer["Settings_DataProblemDiskFull"];
                }

                var step = _backup.LastErrorStep switch
                {
                    "copy" => "Settings_DataProblemStepCopy",
                    "check" => "Settings_DataProblemStepCheck",
                    "save" => "Settings_DataProblemStepSave",
                    _ => string.Empty,
                };
                return step.Length == 0 || detail.Length == 0
                    ? _localizer["Settings_DataProblemFailed"]
                    : _localizer.Format("Settings_DataProblemFailedAt", _localizer[step], detail);
            default:
                return string.Empty;
        }

        static string Append(string text, string detail) => detail.Length == 0 ? text : text + " (" + detail + ")";
    }

    private string Stamp(DateTime utc) => _format.Timestamp(AppDatabase.Local(utc));

    private async Task LoadListAsync()
    {
        if (!HasRecoveryKey)
        {
            Rows.Clear();
            OnPropertyChanged(nameof(HasNoRows));
            return;
        }

        try
        {
            var listing = await Task.Run(_backup.ListAsync);
            Rows.Clear();
            var index = 0;
            foreach (var entry in listing.Entries)
            {
                var place = entry.IsLocal && entry.IsOnDrive ? "Settings_DataPlaceBoth" : entry.IsOnDrive ? "Settings_DataPlaceDrive" : "Settings_DataPlaceLocal";
                Rows.Add(new BackupRowViewModel(entry, Stamp(entry.CreatedUtc), Size(entry.SizeBytes), Duration(entry.DurationSeconds), _localizer[place], index++ % 2 == 1));
            }

            ListNote = listing.DriveReachable ? string.Empty : _localizer["Settings_DataListOffline"];
        }
        catch (PermissionDeniedException)
        {
            Rows.Clear();
        }

        OnPropertyChanged(nameof(HasNoRows));
    }

    /// <summary>"42 s" or "1 min 12 s"; a dash for backups made before durations were recorded.</summary>
    private string Duration(double? seconds)
    {
        if (seconds is not { } value)
        {
            return "–";
        }

        var total = (int)Math.Max(1, Math.Round(value));
        return total < 60
            ? _localizer.Format("Settings_DataSeconds", total)
            : _localizer.Format("Settings_DataMinutes", total / 60, total % 60);
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1_048_576 => (bytes / 1_048_576d).ToString("0.#", CultureInfo.CurrentCulture) + " MB",
        >= 1024 => (bytes / 1024d).ToString("0", CultureInfo.CurrentCulture) + " KB",
        _ => bytes.ToString(CultureInfo.CurrentCulture) + " B",
    };

    // Commands ----------------------------------------------------------------------------------------------------

    [RelayCommand]
    private void CreateKey()
    {
        try
        {
            ShownKey = _backup.CreateRecoveryKey();
            IsKeyShown = true;
            PrintMessage = string.Empty;
            UserFeedback.Success("Toast_BackupKeyCreated");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }
    }

    [RelayCommand]
    private async Task CopyKeyAsync()
    {
        _clipboard.SetText(ShownKey, isSensitive: true);
        IsKeyCopied = true;
        await Task.Delay(TimeSpan.FromSeconds(2));
        IsKeyCopied = false;
    }

    [RelayCommand]
    private async Task PrintKeyAsync()
    {
        var printed = await _printer.PrintAsync(_localizer["Recovery_PrintTitle"], _localizer["Recovery_PrintNote"], ShownKey);
        PrintMessage = printed ? string.Empty : _localizer["Recovery_PrintFailed"];
    }

    /// <summary>"I have stored it": the key leaves the screen for good.</summary>
    [RelayCommand]
    private void DismissKey() => ClearKey();

    [RelayCommand]
    private async Task ConnectAsync()
    {
        ConnectError = string.Empty;
        try
        {
            await UserFeedback.RunAsync("Busy_ConnectingDrive", () => _backup.ConnectAsync());
            UserFeedback.Success("Toast_DriveConnected");
            await LoadListAsync();
        }
        catch (DriveAuthException)
        {
            ConnectError = _localizer["Settings_DataConnectFailed"];
        }
        catch (DriveUnavailableException)
        {
            ConnectError = _localizer["Settings_DataProblemOffline"];
        }
        catch (PermissionDeniedException)
        {
            ConnectError = _localizer["Sales_VoidNotAllowed"];
        }
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        try
        {
            _backup.Disconnect();
            UserFeedback.Success("Toast_DriveDisconnected");
            await LoadListAsync();
        }
        catch (PermissionDeniedException)
        {
            ConnectError = _localizer["Sales_VoidNotAllowed"];
        }
    }

    // Backing up pop-up (BackupProgressDialog): what is being saved and where, the current step, a bar and Cancel.
    [ObservableProperty]
    public partial bool IsBackingUp { get; set; }

    [ObservableProperty]
    public partial double BackupPercent { get; set; }

    public string BackupPercentText => BackupPercent.ToString("0", CultureInfo.CurrentCulture) + " %";

    [ObservableProperty]
    public partial string BackupStageText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BackupWhereText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanCancelBackup { get; set; }

    private CancellationTokenSource? _backupCancel;

    partial void OnBackupPercentChanged(double value) => OnPropertyChanged(nameof(BackupPercentText));

    [RelayCommand]
    private void CancelBackup()
    {
        if (!CanCancelBackup)
        {
            return;
        }

        CanCancelBackup = false;
        BackupStageText = _localizer["Settings_DataBackupCancelling"];
        _backupCancel?.Cancel();
    }

    private void OnBackupStage(BackupStage stage)
    {
        if (!IsBackingUp || _backupCancel is { IsCancellationRequested: true })
        {
            return;
        }

        BackupStageText = _localizer[stage switch
        {
            BackupStage.Encrypting => "Settings_DataBackupStageEncrypting",
            BackupStage.Checking => "Settings_DataBackupStageChecking",
            BackupStage.Saving => "Settings_DataBackupStageSaving",
            BackupStage.Uploading => "Settings_DataBackupStageUploading",
            _ => "Settings_DataBackupStageCopying",
        }];
    }

    private void OnBackupProgress(double fraction)
    {
        if (IsBackingUp)
        {
            BackupPercent = Math.Max(BackupPercent, Math.Round(Math.Clamp(fraction, 0d, 1d) * 100, 1));
        }
    }

    [RelayCommand]
    private async Task BackUpNowAsync()
    {
        using var cancel = new CancellationTokenSource();
        _backupCancel = cancel;
        var local = _backup.LocalKeep != BackupRules.NotActive;
        var cloud = IsDriveConnected && _backup.CloudKeep != BackupRules.NotActive;
        BackupWhereText = _localizer[local && cloud ? "Settings_DataBackupWhereBoth" : cloud ? "Settings_DataBackupWhereCloud" : "Settings_DataBackupWhereLocal"];
        BackupPercent = 0;
        BackupStageText = _localizer["Settings_DataBackupStageCopying"];
        CanCancelBackup = true;
        IsBackingUp = true;
        try
        {
            var outcome = await _backup.BackUpNowAsync(new Progress<double>(OnBackupProgress), new Progress<BackupStage>(OnBackupStage), cancel.Token);
            var cancelled = cancel.IsCancellationRequested;
            IsBackingUp = false;
            if (outcome.Error == BackupErrors.NothingActive)
            {
                UserFeedback.Info("Toast_BackupNothingActive");
            }
            else if (cancelled)
            {
                UserFeedback.Info("Toast_BackupCancelledKept");
            }
            else if (!outcome.LocalDone)
            {
                // The toast says what failed and why (same text as under the schedule), not just that it failed.
                UserFeedback.Show(ToastKind.Error, DescribeProblem());
            }
            else if (outcome.CloudAttempted && !outcome.CloudDone)
            {
                UserFeedback.Show(ToastKind.Info, _localizer["Toast_BackupLocalOnly"] + " " + DescribeProblem());
            }
            else
            {
                UserFeedback.Success("Toast_BackupDone");
            }

            await LoadListAsync();
        }
        catch (OperationCanceledException)
        {
            IsBackingUp = false;
            UserFeedback.Info("Toast_BackupCancelled");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }
        finally
        {
            _backupCancel = null;
            IsBackingUp = false;
        }
    }

    /// <summary>The Restore button of a row: opens the restore confirmation dialog.</summary>
    public void AskRestore(BackupRowViewModel row)
    {
        ClearRestore();
        Pending = row;
        RestoreTitle = _localizer.Format("Settings_DataRestoreTitle", row.DateText);
    }

    // Before the restore starts this closes the dialog. While it runs it asks the restore to stop; the current data is never touched.
    [RelayCommand]
    private void CancelRestore()
    {
        if (!IsRestoreRunning)
        {
            ClearRestore();
            return;
        }

        if (CanCancelRestore)
        {
            CanCancelRestore = false;
            RestoreStageText = _localizer["Settings_DataRestoreCancelling"];
            _restoreCancel?.Cancel();
        }
    }

    private void OnRestoreProgress(RestoreProgress step)
    {
        if (!IsRestoreRunning)
        {
            return;
        }

        RestorePercent = Math.Max(RestorePercent, Math.Round(step.Fraction * 100, 1));
        if (_restoreCancel is { IsCancellationRequested: true })
        {
            return;
        }

        RestoreStageText = _localizer[step.Stage switch
        {
            RestoreStage.Downloading => "Settings_DataRestoreStageDownloading",
            RestoreStage.Checking => "Settings_DataRestoreStageChecking",
            RestoreStage.Securing => "Settings_DataRestoreStageSecuring",
            RestoreStage.SafetyCopy => "Settings_DataRestoreStageSafety",
            RestoreStage.Finishing => "Settings_DataRestoreStageFinishing",
            _ => "Settings_DataRestoreStagePreparing",
        }];
        CanCancelRestore = step.Stage != RestoreStage.Finishing;
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (Pending is not { } row)
        {
            return;
        }

        RestoreError = string.Empty;
        var recovery = RecoveryKeyInput.Trim().Length == 0 ? null : RecoveryKeyInput;
        var code = OwnerCode;
        try
        {
            // A wrong code is answered on the form itself, before the dialog turns into the progress pop-up.
            _backup.AuthorizeRestore(code);
        }
        catch (PermissionDeniedException error)
        {
            RestoreError = _localizer[error.Error == AuthorizationError.ApprovalLocked ? "Settings_DataRestoreLocked" : "Settings_DataRestoreBadCode"];
            OwnerCode = string.Empty;
            return;
        }

        using var cancel = new CancellationTokenSource();
        _restoreCancel = cancel;
        RestorePercent = 0;
        RestoreStageText = _localizer["Settings_DataRestoreStagePreparing"];
        RestoreSummaryText = _localizer.Format("Settings_DataRestoreInfo", row.DateText, row.SizeText, row.LocationText);
        CanCancelRestore = true;
        IsRestoreRunning = true;
        var succeeded = false;
        try
        {
            // Everything heavy runs off the UI thread, so the window stays responsive. On success the app restarts, so the pop-up simply stays up.
            await _backup.RestoreAsync(row.Entry, recovery, code, new Progress<RestoreProgress>(OnRestoreProgress), cancel.Token);
            succeeded = true;
            return;
        }
        catch (OperationCanceledException)
        {
            ClearRestore();
            UserFeedback.Info("Toast_RestoreCancelled");
            return;
        }
        catch (PermissionDeniedException error)
        {
            RestoreError = _localizer[error.Error == AuthorizationError.ApprovalLocked ? "Settings_DataRestoreLocked" : "Settings_DataRestoreBadCode"];
            OwnerCode = string.Empty;
        }
        catch (BackupException error)
        {
            RestoreError = _localizer[error.Reason switch
            {
                BackupCheck.NewerVersion => "Settings_DataRestoreNewer",
                BackupCheck.Damaged => "Settings_DataRestoreDamaged",
                _ => "Settings_DataRestoreCannotOpen",
            }];
        }
        catch (Exception error) when (error is DriveUnavailableException or DriveAuthException or IOException)
        {
            RestoreError = _localizer["Settings_DataRestoreDownload"];
        }
        finally
        {
            _restoreCancel = null;

            // A failed restore goes back to the form with its reason; a successful one keeps the pop-up up until the app restarts.
            if (!succeeded)
            {
                IsRestoreRunning = false;
            }
        }
    }

    /// <summary>The trash button of a row: opens the confirmation in place above the list.</summary>
    public void AskDelete(BackupRowViewModel row)
    {
        ClearRestore();
        PendingDelete = row;
        DeleteTitle = _localizer.Format("Settings_DataDeleteTitle", row.DateText);
        var entry = row.Entry;
        DeleteWarning = _localizer[entry.IsLocal && entry.IsOnDrive ? "Settings_DataDeleteBoth"
            : entry.IsOnDrive ? "Settings_DataDeleteDrive" : "Settings_DataDeleteLocal"];
    }

    [RelayCommand]
    private void CancelDelete() => PendingDelete = null;

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (PendingDelete is not { } row)
        {
            return;
        }

        PendingDelete = null;
        try
        {
            await UserFeedback.RunAsync("Busy_DeletingBackup", () => _backup.DeleteBackupAsync(row.Entry));
            UserFeedback.Success("Toast_BackupDeleted");
        }
        catch (Exception error) when (error is DriveUnavailableException or DriveAuthException)
        {
            UserFeedback.Error("Toast_BackupDeleteDrive");
        }
        catch (PermissionDeniedException)
        {
            UserFeedback.Error("Toast_BackupDeleteDenied");
        }

        await LoadListAsync();
    }

    private void ClearRestore()
    {
        PendingDelete = null;
        Pending = null;
        IsRestoreRunning = false;
        RecoveryKeyInput = string.Empty;
        OwnerCode = string.Empty;
        RestoreError = string.Empty;
    }

    private void ClearKey()
    {
        ShownKey = string.Empty;
        IsKeyShown = false;
        PrintMessage = string.Empty;
    }
}
