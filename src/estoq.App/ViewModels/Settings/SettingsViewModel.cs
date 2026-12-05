using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Feedback;
using Estoq.Core.Roles;
using Estoq.Core.Setup;
using Estoq.Core.Settings;

namespace Estoq.App.ViewModels.Settings;

/// <summary>
/// The Settings pop-up (docs/features/settings.md): a list of sections on the left (only those the role may open) and the
/// selected section on the right. Account, Preferences and Store edits are saved together by Save changes (the pop-up stays
/// open and the button shows "Saved" until something changes again); Staff and Discounts apply as they are made; exchange rates wait for Save changes too. A singleton, like the other pop-ups; <see cref="Reset"/> runs each time it opens.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;

    public SettingsViewModel(
        ISessionService session,
        ILocalizer localizer,
        AccountSettingsViewModel account,
        PreferencesViewModel preferences,
        StoreSettingsViewModel store,
        StaffSettingsViewModel staff,
        DiscountsSettingsViewModel discounts,
        ExchangeRatesViewModel rates,
        SecuritySettingsViewModel security,
        DataSettingsViewModel data)
    {
        _session = session;
        _save.Changed += (_, _) => OnPropertyChanged(nameof(IsSaved));
        _localizer = localizer;
        Account = account;
        Preferences = preferences;
        Store = store;
        Staff = staff;
        Discounts = discounts;
        Rates = rates;
        Security = security;
        Data = data;

        Sections =
        [
            new SettingsSectionItemViewModel(SettingsSection.Account, "\uF0D3"),
            new SettingsSectionItemViewModel(SettingsSection.Preferences, "\uE8B8"),
            new SettingsSectionItemViewModel(SettingsSection.Store, "\uE9B2"),
            new SettingsSectionItemViewModel(SettingsSection.Staff, "\uE899"),
            new SettingsSectionItemViewModel(SettingsSection.Discounts, "\uF05B"),
            new SettingsSectionItemViewModel(SettingsSection.ExchangeRates, "\uE8D4"),
            new SettingsSectionItemViewModel(SettingsSection.Security, "\uE899"),
            new SettingsSectionItemViewModel(SettingsSection.Data, "\uE935"),
        ];

        Account.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AccountSettingsViewModel.IsDirty)) { Edited(Account.IsDirty); } };
        Preferences.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PreferencesViewModel.IsDirty)) { Edited(Preferences.IsDirty); } };
        Store.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StoreSettingsViewModel.IsDirty)) { Edited(Store.IsDirty); } };
        Rates.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ExchangeRatesViewModel.IsDirty)) { Edited(Rates.IsDirty); } };
        _localizer.LanguageChanged += (_, _) => RefreshStrings();
    }

    /// <summary>Raised when the section area should show its top: a different section was picked, or the pop-up was opened.</summary>
    public event EventHandler? ScrollToTopRequested;

    public AccountSettingsViewModel Account { get; }

    public PreferencesViewModel Preferences { get; }

    public StoreSettingsViewModel Store { get; }

    public StaffSettingsViewModel Staff { get; }

    public DiscountsSettingsViewModel Discounts { get; }

    public ExchangeRatesViewModel Rates { get; }

    public SecuritySettingsViewModel Security { get; }

    public DataSettingsViewModel Data { get; }

    /// <summary>
    /// True from a successful save until something is edited again or the pop-up is reopened. The Save changes button shows its
    /// "Saved" state meanwhile (docs/technical/ui-implementation.md, "Save feedback").
    /// </summary>
    public bool IsSaved => _save.IsSaved && !CanSave;

    private readonly SaveStateMachine _save = new();

    /// <summary>Every section; <see cref="VisibleSections"/> holds the ones the role may open.</summary>
    public IReadOnlyList<SettingsSectionItemViewModel> Sections { get; }

    public ObservableCollection<SettingsSectionItemViewModel> VisibleSections { get; } = [];

    [ObservableProperty]
    public partial SettingsSection Selected { get; set; } = SettingsSection.Account;

    public bool IsAccount => Selected == SettingsSection.Account;

    public bool IsPreferences => Selected == SettingsSection.Preferences;

    public bool IsStore => Selected == SettingsSection.Store;

    public bool IsStaff => Selected == SettingsSection.Staff;

    public bool IsDiscounts => Selected == SettingsSection.Discounts;

    public bool IsRates => Selected == SettingsSection.ExchangeRates;

    public bool IsSecurity => Selected == SettingsSection.Security;

    public bool IsData => Selected == SettingsSection.Data;

    /// <summary>Save changes is on only when Account, Preferences or Store has unsaved edits the role may save (Staff, Discounts and Exchange rates apply as they are made).</summary>
    public bool CanSave => Account.IsDirty || Preferences.IsDirty || Rates.IsDirty
        || (SettingsSections.CanOpen(_session.Role, SettingsSection.Store) && Store.IsDirty);

    /// <summary>Starts a fresh visit: everything reloaded, Account selected and highlighted, scrolled to the top, no unsaved edits.</summary>
    public void Reset()
    {
        Account.Reset();
        Preferences.Reset();
        Store.Reset();
        Staff.Reset();
        Discounts.Reset();
        Rates.Reset();
        Security.Reset();
        Data.Reset();
        _save.Reset();
        RefreshStrings();
        Select(SettingsSection.Account);

        // Account may already have been the selected section (no change event), so the highlight and scroll are set explicitly.
        SyncSelection();
        ScrollToTopRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshStrings()
    {
        var role = _session.Role;
        foreach (var section in Sections)
        {
            section.Title = _localizer[$"Settings_{section.Section}_Title"];
            section.Subtitle = _localizer[$"Settings_{section.Section}_Subtitle"];
        }

        VisibleSections.Clear();
        foreach (var section in Sections.Where(s => SettingsSections.CanOpen(role, s.Section)))
        {
            VisibleSections.Add(section);
        }

        Account.RefreshStrings();
        Preferences.RefreshStrings();
        Store.RefreshStrings();
        Staff.RefreshStrings();
        Discounts.RefreshStrings();
        Rates.RefreshStrings();
        RaiseSectionChanged();
    }

    [RelayCommand]
    private void Select(SettingsSection section)
    {
        if (!SettingsSections.CanOpen(_session.Role, section))
        {
            return;
        }

        Selected = section;
    }

    /// <summary>
    /// Validates and saves every edited section together. Selects the section that has a problem. The pop-up stays open and
    /// <see cref="IsSaved"/> turns on so the button shows that everything was saved.
    /// </summary>
    [RelayCommand]
    private void Save()
    {
        if (!CanSave)
        {
            return;
        }

        var storeAllowed = SettingsSections.CanOpen(_session.Role, SettingsSection.Store);
        if (Account.IsDirty && !Account.Validate())
        {
            Select(SettingsSection.Account);
            return;
        }

        if (storeAllowed && Store.IsDirty && !Store.Validate())
        {
            Select(SettingsSection.Store);
            return;
        }

        if (storeAllowed && Store.IsDirty && !Store.Apply())
        {
            Select(SettingsSection.Store);
            return;
        }

        if (Rates.IsDirty && !Rates.Apply())
        {
            Select(SettingsSection.ExchangeRates);
            return;
        }

        if (!_save.Begin())
        {
            return;
        }

        try
        {
            if (Account.IsDirty)
            {
                Account.Apply();
            }

            if (Preferences.IsDirty)
            {
                Preferences.Apply();
            }
        }
        catch
        {
            _save.Fail();
            throw;
        }

        _save.Succeed();
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(IsSaved));

        // The store language switch rebuilds the screens (the pop-up stays open and keeps its Saved state), so it goes last.
        var chosen = Store.SavedLanguage;
        if (chosen != _localizer.Language)
        {
            _localizer.SetLanguage(chosen);
            _localizer.Remember();
        }

        UserFeedback.Success("Toast_SettingsSaved");
    }

    /// <summary>Sign-out: drops the Saved state, the staff form and anything sensitive shown here; <see cref="Reset"/> reloads everything on the next open.</summary>
    public void ResetForSignOut()
    {
        _save.Reset();
        Account.ClearForSignOut();
        Staff.ClearForSignOut();
        Security.Reset();
        Data.ClearForSignOut();
    }

    partial void OnSelectedChanged(SettingsSection value)
    {
        if (value == SettingsSection.Data)
        {
            Data.OnShown();
        }

        SyncSelection();
        RaiseSectionChanged();
        ScrollToTopRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Marks the entry of the selected section in the list on the left.</summary>
    private void SyncSelection()
    {
        foreach (var section in Sections)
        {
            section.IsSelected = section.Section == Selected;
        }
    }

    /// <summary>An edit after a save clears the Saved state; Save changes follows the unsaved edits.</summary>
    private void Edited(bool isDirty)
    {
        if (isDirty)
        {
            _save.Edit();
        }

        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(IsSaved));
    }

    private void RaiseSectionChanged()
    {
        OnPropertyChanged(nameof(IsAccount));
        OnPropertyChanged(nameof(IsPreferences));
        OnPropertyChanged(nameof(IsStore));
        OnPropertyChanged(nameof(IsStaff));
        OnPropertyChanged(nameof(IsDiscounts));
        OnPropertyChanged(nameof(IsRates));
        OnPropertyChanged(nameof(IsSecurity));
        OnPropertyChanged(nameof(IsData));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(IsSaved));
    }
}
