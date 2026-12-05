using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Backup;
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
            _backup.SetRetention(BackupRules.LocalChoices[LocalKeepIndex], BackupRules.CloudChoices[CloudKeepIndex]);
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
            LocalKeepChoices.Add(_localizer.Format("Settings_DataKeepCount", n));
        }

        CloudKeepChoices.Clear();
        foreach (var n in BackupRules.CloudChoices)
        {
            CloudKeepChoices.Add(_localizer.Format("Settings_DataKeepCount", n));
        }
    }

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
            CloudKeepIndex = BackupRules.CloudChoices.ToList().IndexOf(_backup.CloudKeep);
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

        ProblemText = _backup.LastError switch
        {
            BackupErrors.Offline => _localizer["Settings_DataProblemOffline"],
            BackupErrors.Auth => _localizer["Settings_DataProblemAuth"],
            BackupErrors.Failed => _localizer["Settings_DataProblemFailed"],
            _ => string.Empty,
        };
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

    [RelayCommand]
    private async Task BackUpNowAsync()
    {
        try
        {
            var outcome = await UserFeedback.RunWithProgressAsync("Busy_BackingUp", progress => _backup.BackUpNowAsync(progress));
            if (!outcome.LocalDone)
            {
                UserFeedback.Error("Toast_BackupFailed");
            }
            else if (outcome.CloudAttempted && !outcome.CloudDone)
            {
                UserFeedback.Info("Toast_BackupLocalOnly");
            }
            else
            {
                UserFeedback.Success("Toast_BackupDone");
            }

            await LoadListAsync();
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }
    }

    /// <summary>The Restore button of a row: opens the confirmation in place of the list's actions.</summary>
    public void AskRestore(BackupRowViewModel row)
    {
        ClearRestore();
        Pending = row;
        RestoreTitle = _localizer.Format("Settings_DataRestoreTitle", row.DateText);
    }

    [RelayCommand]
    private void CancelRestore() => ClearRestore();

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (Pending is not { } row)
        {
            return;
        }

        RestoreError = string.Empty;
        try
        {
            var recovery = RecoveryKeyInput.Trim().Length == 0 ? null : RecoveryKeyInput;
            await UserFeedback.RunAsync("Busy_Restoring", () => _backup.RestoreAsync(row.Entry, recovery, OwnerCode));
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
