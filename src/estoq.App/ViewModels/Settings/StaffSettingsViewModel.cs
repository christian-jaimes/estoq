using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Roles;
using Estoq.Core.Settings;

namespace Estoq.App.ViewModels.Settings;

/// <summary>One staff row in the table (mockup 11).</summary>
public sealed partial class StaffRowViewModel : ObservableObject
{
    public StaffRowViewModel(StaffMember member, string roleText, string statusText, bool canManage, bool isAlternate)
    {
        Member = member;
        RoleText = roleText;
        StatusText = statusText;
        CanManage = canManage;
        IsAlternateRow = isAlternate;
        Initials = AccountSettingsViewModel.MakeInitials(member.Name);
    }

    public StaffMember Member { get; }

    public Guid Id => Member.Id;

    public string Name => Member.Name;

    /// <summary>The email, or the sign-in code hint when the person has none.</summary>
    public string Detail => Member.Email.Length > 0 ? Member.Email : string.Empty;

    public bool HasDetail => Member.Email.Length > 0;

    public string Initials { get; }

    public string RoleText { get; }

    public string StatusText { get; }

    /// <summary>Badge colour kind: success when active, danger when inactive (the words carry the meaning).</summary>
    public string StatusKind => Member.Status == AccountStatus.Active ? "success" : "danger";

    public bool IsActive => Member.Status == AccountStatus.Active;

    public bool IsInactive => !IsActive;

    /// <summary>False when this person's role may not edit or deactivate this account (a manager looking at the owner).</summary>
    public bool CanManage { get; }

    public bool IsAlternateRow { get; }

    /// <summary>Menu text for the activate or deactivate action.</summary>
    public string ToggleStatusText { get; set; } = string.Empty;
}

/// <summary>
/// The Staff section: search, status filter, table, and an Add or edit form. Each change applies at once through
/// <see cref="ISettingsService"/> (which enforces the rules and writes the audit entry); it does not wait for Save changes.
/// </summary>
public sealed partial class StaffSettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;
    private Guid? _editingId;

    public StaffSettingsViewModel(ISettingsService settings, ISessionService session, ILocalizer localizer)
    {
        _settings = settings;
        _session = session;
        _localizer = localizer;
        _settings.Changed += (_, _) => Refresh();
    }

    public ObservableCollection<StaffRowViewModel> Rows { get; } = [];

    /// <summary>Roles offered in the form: the owner can pick Manager or Cashier; a manager can only add cashiers, and nobody else's role changes.</summary>
    public ObservableCollection<RoleChoice> FormRoles { get; } = [];

    private IReadOnlyList<RoleChoice> _allRoles = [];

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    /// <summary>0 all, 1 active, 2 inactive.</summary>
    [ObservableProperty]
    public partial int StatusFilterIndex { get; set; }

    public bool HasRows => Rows.Count > 0;

    public bool HasNoRows => Rows.Count == 0;

    // The Add or edit form.
    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string FormTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FormName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FormEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial RoleChoice? FormRole { get; set; }

    [ObservableProperty]
    public partial string FormError { get; set; } = string.Empty;

    /// <summary>True while an existing person is open in the form: it then offers Regenerate code and Activate or Deactivate.</summary>
    [ObservableProperty]
    public partial bool IsEditingExisting { get; set; }

    [ObservableProperty]
    public partial string EditToggleText { get; set; } = string.Empty;

    /// <summary>Only the owner can change a role. False for managers and when editing the owner.</summary>
    [ObservableProperty]
    public partial bool CanChangeRole { get; set; } = true;

    [ObservableProperty]
    public partial string FormCodeHint { get; set; } = string.Empty;

    /// <summary>A message after a change, for example the new sign-in code to hand to the person.</summary>
    [ObservableProperty]
    public partial string Notice { get; set; } = string.Empty;

    public bool HasNotice => Notice.Length > 0;

    public void Reset()
    {
        Search = string.Empty;
        StatusFilterIndex = 0;
        CloseForm();
        Notice = string.Empty;
        RefreshStrings();
    }

    /// <summary>Sign-out: closes the add/edit form and drops the notice (it can hold a new person's sign-in code).</summary>
    public void ClearForSignOut()
    {
        CloseForm();
        Notice = string.Empty;
    }

    public void RefreshStrings()
    {
        _allRoles = [new RoleChoice(UserRole.Manager, _localizer[$"Role_{UserRole.Manager}"]), new RoleChoice(UserRole.Cashier, _localizer[$"Role_{UserRole.Cashier}"])];
        Refresh();
    }

    /// <summary>Fills the role picker. Only the owner can choose a role; for everyone else it shows the one role that applies and is disabled.</summary>
    private void SetRoleChoices(UserRole current)
    {
        var isOwner = _session.Role == UserRole.Owner;
        CanChangeRole = isOwner && current != UserRole.Owner;
        FormRoles.Clear();
        if (CanChangeRole)
        {
            foreach (var role in _allRoles)
            {
                FormRoles.Add(role);
            }
        }
        else
        {
            FormRoles.Add(new RoleChoice(current, _localizer[$"Role_{current}"]));
        }

        FormRole = FormRoles.FirstOrDefault(r => r.Role == current) ?? FormRoles[0];
    }

    [RelayCommand]
    private void Add()
    {
        _editingId = null;
        FormTitle = _localizer["Settings_StaffAddTitle"];
        FormName = FormEmail = FormError = string.Empty;
        SetRoleChoices(UserRole.Cashier);
        IsEditingExisting = false;
        FormCodeHint = _localizer["Settings_StaffCodeHintNew"];
        Notice = string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private void Edit(StaffRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        _editingId = row.Id;
        FormTitle = _localizer.Format("Settings_StaffEditTitle", row.Name);
        FormName = row.Name;
        FormEmail = row.Member.Email;
        FormError = string.Empty;
        SetRoleChoices(row.Member.Role);
        IsEditingExisting = true;
        EditToggleText = row.ToggleStatusText;
        FormCodeHint = string.Empty;
        Notice = string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private void SaveForm()
    {
        var role = FormRole?.Role ?? UserRole.Cashier;
        var isNew = _editingId is null;
        StaffError error;
        if (_editingId is { } id)
        {
            error = _settings.EditStaff(id, FormName, FormEmail, role);
        }
        else
        {
            error = _settings.AddStaff(FormName, FormEmail, role, out var added);
            if (error == StaffError.None && added is not null)
            {
                Notice = _localizer.Format("Settings_StaffAddedNotice", added.Name, added.Code);
            }
        }

        if (error != StaffError.None)
        {
            FormError = _localizer[$"Settings_StaffError_{error}"];
            return;
        }

        CloseForm();
        UserFeedback.Success(isNew ? "Toast_StaffAdded" : "Toast_StaffSaved");
    }

    [RelayCommand]
    private void CancelForm() => CloseForm();

    [RelayCommand]
    private void ToggleStatus(StaffRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        var next = row.IsActive ? AccountStatus.Inactive : AccountStatus.Active;
        var error = _settings.SetStaffStatus(row.Id, next);
        Notice = string.Empty;
        if (error == StaffError.None)
        {
            UserFeedback.Success("Toast_StaffStatus");
        }
        else
        {
            UserFeedback.Error($"Settings_StaffError_{error}");
        }
    }

    [RelayCommand]
    private void RegenerateCode(StaffRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        var error = _settings.RegenerateStaffCode(row.Id);
        Notice = error == StaffError.None
            ? _localizer.Format("Settings_StaffCodeNotice", row.Name, _settings.Staff.First(m => m.Id == row.Id).Code)
            : _localizer[$"Settings_StaffError_{error}"];
    }

    [RelayCommand]
    private void RegenerateEdited()
    {
        if (_editingId is { } id && Rows.FirstOrDefault(r => r.Id == id) is { } row)
        {
            RegenerateCode(row);
            CloseForm();
        }
    }

    [RelayCommand]
    private void ToggleEditedStatus()
    {
        if (_editingId is { } id && Rows.FirstOrDefault(r => r.Id == id) is { } row)
        {
            ToggleStatus(row);
            CloseForm();
        }
    }

    [RelayCommand]
    private void DismissNotice() => Notice = string.Empty;

    private void CloseForm()
    {
        IsEditing = false;
        _editingId = null;
        FormError = string.Empty;
    }

    private void Refresh()
    {
        var actor = _session.Role;
        var query = Search.Trim();
        var rows = _settings.Staff
            .Where(m => StatusFilterIndex == 0 || (StatusFilterIndex == 1) == (m.Status == AccountStatus.Active))
            .Where(m => query.Length == 0
                || m.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || m.Email.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .Select((m, i) => new StaffRowViewModel(
                m,
                _localizer[$"Role_{m.Role}"],
                _localizer[$"Status_{m.Status}"],
                RolePermissions.CanManageAccount(actor, m.Role),
                i % 2 == 1)
            {
                ToggleStatusText = _localizer[m.Status == AccountStatus.Active ? "Settings_StaffDeactivate" : "Settings_StaffActivate"],
            })
            .ToList();

        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasNoRows));
    }

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnStatusFilterIndexChanged(int value) => Refresh();

    partial void OnNoticeChanged(string value) => OnPropertyChanged(nameof(HasNotice));
}
