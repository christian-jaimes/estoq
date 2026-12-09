using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Estoq.App.Services;
using Estoq.Core.Catalog;
using Estoq.Core.Roles;
using Estoq.Infrastructure.Backup;
using Estoq.Infrastructure.Catalog;
using Estoq.UseCases.Security;

namespace Estoq.App.ViewModels.Settings;

/// <summary>One optional folder level in the catalog's structure table.</summary>
public sealed partial class CatalogLevelRowViewModel(CatalogLevel level, string name, bool isOn, bool isAlternate) : ObservableObject
{
    public CatalogLevel Level { get; } = level;

    public string Name { get; } = name;

    public bool IsAlternateRow { get; } = isAlternate;

    [ObservableProperty]
    public partial bool IsOn { get; set; } = isOn;

    [ObservableProperty]
    public partial string PositionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }
}

/// <summary>
/// The Google Drive catalog card in Settings > Store (owner only; docs/features/catalog.md): the switch, "In stock only" and the table that orders the folder
/// levels. It is separate from backups, applies at once and is not part of "Save changes". It needs Google Drive to be connected in Settings > Data.
/// </summary>
public sealed partial class CatalogSettingsViewModel : ObservableObject
{
    private readonly IBackupManager _backup;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _format;
    private readonly ISessionService _session;
    private bool _loading;

    public CatalogSettingsViewModel(IBackupManager backup, ILocalizer localizer, IDisplayFormat format, ISessionService session)
    {
        _backup = backup;
        _localizer = localizer;
        _format = format;
        _session = session;
        _backup.Changed += (_, _) => Refresh();
        _localizer.LanguageChanged += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<CatalogLevelRowViewModel> Levels { get; } = [];

    /// <summary>Only the owner sees the card.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    /// <summary>Signed in with Google and the catalog permission approved.</summary>
    [ObservableProperty]
    public partial bool IsAuthenticated { get; set; }

    public bool IsNotAuthenticated => !IsAuthenticated;

    /// <summary>"Update now" shows only while the catalog is on and authenticated; otherwise "Authenticate" shows when not authenticated.</summary>
    public bool ShowUpdateNow => CatalogOn && IsAuthenticated;

    [ObservableProperty]
    public partial bool CatalogOn { get; set; }

    [ObservableProperty]
    public partial bool InStockOnly { get; set; }

    /// <summary>The schedule dropdown: 0 Daily, 1 Weekly, 2 Monthly, 3 Manual only (the order of <see cref="CatalogSchedule"/>).</summary>
    [ObservableProperty]
    public partial int ScheduleIndex { get; set; }

    partial void OnScheduleIndexChanged(int value)
    {
        if (_loading || !Enum.IsDefined((CatalogSchedule)value))
        {
            return;
        }

        try
        {
            _backup.SetCatalogSchedule((CatalogSchedule)value);
            UserFeedback.Success("Toast_CatalogSaved");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
            Refresh();
        }
    }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>The position of the fixed Product row: after the store row and the optional levels.</summary>
    /// <summary>Banding of the fixed Product row: rows alternate from the store row (plain), so the product row is banded when it falls on an odd position.</summary>
    [ObservableProperty]
    public partial bool ProductIsAlternate { get; set; }

    [ObservableProperty]
    public partial string ProductPositionText { get; set; } = "3";

    [ObservableProperty]
    public partial string StructureText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProblemText { get; set; } = string.Empty;

    partial void OnIsAuthenticatedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotAuthenticated));
        OnPropertyChanged(nameof(ShowUpdateNow));
    }

    partial void OnCatalogOnChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowUpdateNow));
        if (!_loading)
        {
            SetCatalog(value);
        }
    }

    partial void OnInStockOnlyChanged(bool value)
    {
        if (!_loading)
        {
            SaveOptions();
        }
    }

    /// <summary>Called when a level's On switch changes.</summary>
    public void LevelSwitched() => SaveOptions();

    /// <summary>Moves a level one place up (<paramref name="direction"/> -1) or down (1).</summary>
    public void Move(CatalogLevelRowViewModel row, int direction)
    {
        var index = Levels.IndexOf(row);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= Levels.Count)
        {
            return;
        }

        Levels.Move(index, target);
        Renumber();
        SaveOptions();
    }

    /// <summary>Reads everything again (the signed-in role may have changed since the card was built).</summary>
    public void Reload() => Refresh();

    public async Task UpdateNowAsync()
    {
        ProblemText = string.Empty;
        try
        {
            _ = await UserFeedback.RunWithProgressAsync("Busy_CatalogUpdating", async progress =>
            {
                await _backup.UpdateCatalogNowAsync(progress);
                return true;
            });
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }

        Refresh();
    }

    private void SetCatalog(bool value)
    {
        ProblemText = string.Empty;
        try
        {
            _backup.SetCatalogEnabled(value);
            UserFeedback.Success(value ? "Toast_CatalogOn" : "Toast_CatalogOff");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }

        Refresh();
    }

    /// <summary>The Authenticate button: signs in with Google and asks for the catalog permission.</summary>
    public async Task AuthenticateAsync()
    {
        ProblemText = string.Empty;
        try
        {
            var done = await UserFeedback.RunAsync("Busy_CatalogPermission", _backup.AuthenticateCatalogAsync);
            if (!done)
            {
                ProblemText = _localizer["Store_CatalogNotAllowed"];
            }
            else
            {
                UserFeedback.Success("Toast_CatalogAuthenticated");
            }
        }
        catch (DriveAuthException)
        {
            ProblemText = _localizer["Settings_DataConnectFailed"];
        }
        catch (DriveUnavailableException)
        {
            ProblemText = _localizer["Store_CatalogOffline"];
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
        }

        Refresh();
    }

    private void SaveOptions()
    {
        if (_loading)
        {
            return;
        }

        try
        {
            _backup.SetCatalogOptions(InStockOnly, [.. Levels.Select(row => new CatalogLevelSetting(row.Level, row.IsOn))]);
            UserFeedback.Success("Toast_CatalogSaved");
        }
        catch (PermissionDeniedException)
        {
            ProblemText = _localizer["Sales_VoidNotAllowed"];
            Refresh();
            return;
        }

        UpdateStructure();
    }

    private void Renumber()
    {
        for (var i = 0; i < Levels.Count; i++)
        {
            Levels[i].PositionText = (i + 2).ToString(System.Globalization.CultureInfo.CurrentCulture);
            Levels[i].CanMoveUp = i > 0;
            Levels[i].CanMoveDown = i < Levels.Count - 1;
        }

        ProductIsAlternate = (Levels.Count + 1) % 2 == 1;
        ProductPositionText = (Levels.Count + 2).ToString(System.Globalization.CultureInfo.CurrentCulture);
    }

    private string LevelName(CatalogLevel level) => _localizer[level == CatalogLevel.ProductType ? "Store_CatalogLevelType" : "Store_CatalogLevelBrand"];

    // "My store > Product type > Brand > Product": what the folders will look like with the current choices.
    private void UpdateStructure() =>
        StructureText = string.Join("  ›  ", new[] { _localizer["Store_CatalogLevelStore"] }
            .Concat(Levels.Where(row => row.IsOn).Select(row => row.Name))
            .Append(_localizer["Store_CatalogLevelProduct"]));

    private void Refresh()
    {
        _loading = true;
        try
        {
            IsVisible = _session.Role == UserRole.Owner;
            IsAuthenticated = _backup.IsCatalogAuthenticated;
            CatalogOn = _backup.CatalogEnabled;
            InStockOnly = _backup.CatalogInStockOnly;
            ScheduleIndex = (int)_backup.CatalogSchedule;
            Levels.Clear();
            var settings = _backup.CatalogLevels;
            for (var i = 0; i < settings.Count; i++)
            {
                var row = new CatalogLevelRowViewModel(settings[i].Level, LevelName(settings[i].Level), settings[i].IsOn, isAlternate: i % 2 == 0);
                row.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(CatalogLevelRowViewModel.IsOn))
                    {
                        LevelSwitched();
                    }
                };
                Levels.Add(row);
            }

            Renumber();
        }
        finally
        {
            _loading = false;
        }

        UpdateStructure();
        StatusText = Describe();
    }

    private string Describe()
    {
        if (!IsAuthenticated)
        {
            return _localizer["Store_CatalogNeedsAuth"];
        }

        if (!CatalogOn)
        {
            return _localizer["Store_CatalogOff"];
        }

        return _backup.CatalogError switch
        {
            CatalogErrors.Access => _localizer["Store_CatalogAccess"],
            CatalogErrors.Offline => _localizer["Store_CatalogOffline"],
            CatalogErrors.Failed => _localizer["Store_CatalogFailed"],
            _ => _backup.LastCatalogUtc is { } updated
                ? _localizer.Format("Store_CatalogUpdated", _format.Timestamp(AppDatabase.Local(updated)), _backup.CatalogProducts)
                : _localizer["Store_CatalogWaiting"],
        };
    }
}
