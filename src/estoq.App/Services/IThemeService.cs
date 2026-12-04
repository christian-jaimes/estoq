using Microsoft.UI.Xaml;

namespace Estoq.App.Services;

public interface IThemeService
{
    ThemePreference Preference { get; }

    /// <summary>True when the dark theme is what the user currently sees.</summary>
    bool IsDark { get; }

    /// <summary>Raised after the displayed theme changes (including a Windows theme change).</summary>
    /// <summary>Where the next theme change grows from (window coordinates), set just before toggling. Cleared once used.</summary>
    Windows.Foundation.Point? RevealOrigin { get; set; }

    event EventHandler? Changed;

    /// <summary>Raised when the person picks a theme (not when Windows changes its own).</summary>
    event EventHandler? PreferenceChanged;

    /// <summary>Binds the service to the root element whose RequestedTheme it controls.</summary>
    void Attach(FrameworkElement root);

    /// <param name="preference">The theme to show.</param>
    /// <param name="animate">False switches at once, with no cross-fade (sign-in, where the window already cross-fades to the shell).</param>
    void Apply(ThemePreference preference, bool animate = true);

    /// <summary>
    /// Switches to <paramref name="preference"/> with the circular reveal growing from the old look to the look after <paramref name="cover"/> ran (sign-in: the form becomes the
    /// skeleton, already in the new theme). Completes once the reveal is running (its pictures animate on the compositor, so the UI thread may be busy afterwards). Without a
    /// reveal (same theme, animations off) it just runs <paramref name="cover"/> and sets the theme.
    /// </summary>
    Task SwitchBehindAsync(ThemePreference preference, Func<Task> cover);

    /// <summary>Switches between light and dark based on what the user currently sees.</summary>
    void Toggle();
}
