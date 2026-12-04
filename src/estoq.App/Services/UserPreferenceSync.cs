using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>
/// Keeps each person's own look: when someone signs in their saved theme, language and glass look are applied, and when they pick a theme or a language
/// while signed in it is saved to their row of the preferences table. People sharing a laptop therefore each get their own settings back; the sign-in
/// screen keeps whatever the last person used.
/// </summary>
public interface IUserPreferenceSync
{
    /// <summary>Applies the preferences of this person. Called by sign-in just before the session starts.</summary>
    void Apply(Guid staffId);

    /// <summary>Shows this person's saved theme at once, before they sign in, and returns the theme that was showing so it can be put back.</summary>
    ThemePreference PreviewTheme(Guid staffId, bool animate = false);

    /// <summary>
    /// Sign-in by code: shows this person's theme with the reveal growing from the sign-in form to what <paramref name="cover"/> puts up (the skeleton), and returns the theme
    /// that was showing. Completes once the reveal is running.
    /// </summary>
    Task<ThemePreference> PreviewThemeBehindAsync(Guid staffId, Func<Task> cover);

    /// <summary>Same reveal as <see cref="PreviewThemeBehindAsync"/> when the theme does not change (same theme, or an email whose theme was shown while typing), so every sign-in looks the same.</summary>
    Task CoverBehindAsync(Func<Task> cover);

    /// <summary>Puts back the theme <see cref="PreviewTheme"/> replaced (wrong code, other account).</summary>
    void RestoreTheme(ThemePreference previous, bool animate = false);
}

public sealed class UserPreferenceSync : IUserPreferenceSync
{
    private readonly ISessionService _session;
    private readonly IUserPreferenceStore _store;
    private readonly IThemeService _theme;
    private readonly ILocalizer _localizer;
    private readonly IStoreSettingsTable _table;
    private readonly IDisplayFormat _display;
    private bool _applying;

    public UserPreferenceSync(ISessionService session, IUserPreferenceStore store, IThemeService theme, ILocalizer localizer, IStoreSettingsTable table, IDisplayFormat display)
    {
        _session = session;
        _store = store;
        _theme = theme;
        _localizer = localizer;
        _table = table;
        _display = display;
        _theme.PreferenceChanged += (_, _) => Save(preferences => preferences with { Theme = _theme.Preference });
        _localizer.LanguageChanged += (_, _) =>
        {
            _localizer.Remember();
        };
    }

    public Task CoverBehindAsync(Func<Task> cover) => _theme.SwitchBehindAsync(_theme.Preference, cover);

    public async Task<ThemePreference> PreviewThemeBehindAsync(Guid staffId, Func<Task> cover)
    {
        var previous = _theme.Preference;
        Task running;
        _applying = true;
        try
        {
            // The preference-changed event fires before the first await, inside this guard.
            running = _theme.SwitchBehindAsync(_store.Load(staffId).Theme, cover);
        }
        finally
        {
            _applying = false;
        }

        await running;
        return previous;
    }

    public ThemePreference PreviewTheme(Guid staffId, bool animate = false)
    {
        var previous = _theme.Preference;
        SetThemeQuietly(_store.Load(staffId).Theme, animate);
        return previous;
    }

    public void RestoreTheme(ThemePreference previous, bool animate = false) => SetThemeQuietly(previous, animate);

    private void SetThemeQuietly(ThemePreference preference, bool animate)
    {
        _applying = true;
        try
        {
            _theme.Apply(preference, animate);
        }
        finally
        {
            _applying = false;
        }
    }

    public void Apply(Guid staffId)
    {
        var preferences = _store.Load(staffId);
        _applying = true;
        try
        {
            GlassBrushes.Apply(preferences.Display);
            _display.Set(preferences.Display);
            // At sign-in the window cross-fades to the shell anyway: no second reveal animation on top (it cost almost half a second).
            _theme.Apply(preferences.Theme, animate: false);

            // The whole app reads the store's language; there is no per-person language.
            var storeLanguage = Enum.TryParse<AppLanguage>(_table.Value(StoreKeys.StoreLanguage), true, out var language) ? language : _localizer.Language;
            _localizer.SetLanguage(storeLanguage);
        }
        finally
        {
            _applying = false;
        }
    }

    private void Save(Func<UserPreferences, UserPreferences> change)
    {
        if (_applying || _session.CurrentUser is not { StaffId: var id } || id == Guid.Empty)
        {
            return;
        }

        _store.Save(id, change(_store.Load(id)));
    }
}
