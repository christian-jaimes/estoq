using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Core.Settings;

namespace Estoq.App.ViewModels.Settings;

/// <summary>One row of the Discounts table: a percentage, its status and the on/off switch of each role.</summary>
public sealed partial class DiscountRowViewModel : ObservableObject
{
    private readonly ILocalizer _localizer;

    public DiscountRowViewModel(DiscountOption option, ILocalizer localizer, bool isAlternate)
    {
        _localizer = localizer;
        Percent = option.Percent;
        PercentText = option.Percent.ToString("0.##", localizer.Culture) + " %";
        IsAlternateRow = isAlternate;
        Update(option);
    }

    public decimal Percent { get; }

    public string PercentText { get; }

    public bool IsAlternateRow { get; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool IsCashierOn { get; set; }

    [ObservableProperty]
    public partial bool IsManagerOn { get; set; }

    [ObservableProperty]
    public partial bool IsOwnerOn { get; set; }

    public string StatusText => _localizer[IsActive ? "Status_Active" : "Status_Inactive"];

    public string StatusKind => IsActive ? "success" : "danger";

    public string ToggleActiveText => _localizer[IsActive ? "Settings_StaffDeactivate" : "Settings_StaffActivate"];

    public string CashierText => OnOff(IsCashierOn);

    public string ManagerText => OnOff(IsManagerOn);

    public string OwnerText => OnOff(IsOwnerOn);

    /// <summary>Shows the saved state of the percentage.</summary>
    public void Update(DiscountOption option)
    {
        IsActive = option.IsActive;
        IsCashierOn = option.Cashier;
        IsManagerOn = option.Manager;
        IsOwnerOn = option.Owner;
    }

    private string OnOff(bool on) => _localizer[on ? "Settings_DiscountOn" : "Settings_DiscountOff"];

    partial void OnIsActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusKind));
        OnPropertyChanged(nameof(ToggleActiveText));
    }

    partial void OnIsCashierOnChanged(bool value) => OnPropertyChanged(nameof(CashierText));

    partial void OnIsManagerOnChanged(bool value) => OnPropertyChanged(nameof(ManagerText));

    partial void OnIsOwnerOnChanged(bool value) => OnPropertyChanged(nameof(OwnerText));
}

/// <summary>
/// The Discounts section (docs/features/settings.md): the percentages the till offers, as a table like Staff. Managers and owners
/// add and remove percentages, activate or deactivate them and switch each one on or off per role. Changes apply at once and are
/// audited; the point of sale reads the saved list every time it opens.
/// </summary>
public sealed partial class DiscountsSettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;
    private DiscountSettings _current = DiscountSettings.Default;

    public DiscountsSettingsViewModel(ISettingsService settings, ISessionService session, ILocalizer localizer)
    {
        _settings = settings;
        _session = session;
        _localizer = localizer;
    }

    public ObservableCollection<DiscountRowViewModel> Rows { get; } = [];

    public bool HasNoRows => Rows.Count == 0;

    [ObservableProperty]
    public partial string NewPercentText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewPercentError { get; set; } = string.Empty;

    /// <summary>Managers and owners edit the list; the section is hidden from cashiers.</summary>
    public bool CanEdit => SettingsSections.CanOpen(_session.Role, SettingsSection.Discounts);

    /// <summary>Loads the saved list and clears the add field.</summary>
    public void Reset()
    {
        _current = _settings.GetDiscounts();
        NewPercentText = string.Empty;
        NewPercentError = string.Empty;
        Rebuild();
        OnPropertyChanged(nameof(CanEdit));
    }

    public void RefreshStrings() => Rebuild();

    [RelayCommand]
    private void Add()
    {
        if (!TryParse(NewPercentText, out var percent))
        {
            NewPercentError = _localizer["Error_InvalidDiscountPercent"];
            return;
        }

        var error = _current.Add(percent, out var next);
        if (error != DiscountListError.None)
        {
            NewPercentError = _localizer[error == DiscountListError.Duplicate ? "Error_DiscountDuplicate" : "Error_InvalidDiscountPercent"];
            return;
        }

        if (Save(next))
        {
            NewPercentText = string.Empty;
            Rebuild();
        }
    }

    public void Remove(DiscountRowViewModel row)
    {
        if (_current.Remove(row.Percent, out var next) == DiscountListError.None && Save(next))
        {
            Rebuild();
        }
    }

    public void ToggleActive(DiscountRowViewModel row)
    {
        if (_current.SetActive(row.Percent, !row.IsActive, out var next) == DiscountListError.None && Save(next))
        {
            Refresh(row);
        }
    }

    public void SetRole(DiscountRowViewModel row, UserRole role, bool on)
    {
        if (_current.SetRole(row.Percent, role, on, out var next) == DiscountListError.None)
        {
            Save(next);
        }

        // A refused save puts the switch back to what is stored.
        Refresh(row);
    }

    private bool Save(DiscountSettings next)
    {
        if (!_settings.SaveDiscounts(next))
        {
            return false;
        }

        _current = next;
        UserFeedback.Success("Toast_DiscountsSaved");
        return true;
    }

    private void Refresh(DiscountRowViewModel row)
    {
        if (_current.Options.FirstOrDefault(option => option.Percent == row.Percent) is { } option)
        {
            row.Update(option);
        }
    }

    private void Rebuild()
    {
        Rows.Clear();
        var index = 0;
        foreach (var option in _current.Options.OrderBy(option => option.Percent))
        {
            Rows.Add(new DiscountRowViewModel(option, _localizer, index++ % 2 == 1));
        }

        OnPropertyChanged(nameof(HasNoRows));
    }

    private bool TryParse(string text, out decimal value) =>
        decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, _localizer.Culture, out value)
        || decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    // The field clears its own "numbers only" message; anything else (for example "already in the list") goes when the text changes.
    partial void OnNewPercentTextChanged(string value)
    {
        if (NewPercentError != _localizer["Error_InvalidDiscountPercent"])
        {
            NewPercentError = string.Empty;
        }
    }
}
