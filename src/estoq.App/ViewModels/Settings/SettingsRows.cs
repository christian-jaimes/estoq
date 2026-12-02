using CommunityToolkit.Mvvm.ComponentModel;
using Estoq.Core.Roles;
using Estoq.Core.Settings;

namespace Estoq.App.ViewModels.Settings;

/// <summary>One entry of the section list on the left of the Settings pop-up.</summary>
public sealed partial class SettingsSectionItemViewModel : ObservableObject
{
    public SettingsSectionItemViewModel(SettingsSection section, string glyph)
    {
        Section = section;
        Glyph = glyph;
    }

    public SettingsSection Section { get; }

    /// <summary>Material glyph for the section.</summary>
    public string Glyph { get; }

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Subtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A role as shown in pickers and badges.</summary>
public sealed record RoleChoice(UserRole Role, string Name);
