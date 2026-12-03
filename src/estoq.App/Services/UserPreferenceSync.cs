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
            Save(preferences => preferences with { Language = _localizer.Language });
        };
    }

    public void Apply(Guid staffId)
    {
        var preferences = _store.Load(staffId);
        _applying = true;
        try
        {
            GlassBrushes.Apply(preferences.Display);
            _display.Set(preferences.Display);
            _theme.Apply(preferences.Theme);

            // Someone who never picked a language reads the store's.
            var storeLanguage = Enum.TryParse<AppLanguage>(_table.Value(StoreKeys.StoreLanguage), true, out var language) ? language : _localizer.Language;
            _localizer.SetLanguage(preferences.Language ?? storeLanguage);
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
