using CommunityToolkit.Mvvm.ComponentModel;
using Estoq.App.Services;
using Estoq.Core.Settings;
using Estoq.Core.Setup;

namespace Estoq.App.ViewModels.Settings;

/// <summary>
/// The Preferences section: how the app looks and reads for the signed-in person. Language and theme come from their own
/// services; date format, time format and first day of the week from <see cref="ISettingsService"/>. Open to every role.
/// Edits stay local until <see cref="Apply"/> (Save changes); language and theme take effect then.
/// </summary>
public sealed partial class PreferencesViewModel : ObservableObject
{
    private static readonly DateTime Example = new(2026, 11, 30, 15, 5, 0);

    private readonly ISettingsService _settings;
    private readonly ILocalizer _localizer;
    private readonly IThemeService _theme;
    private DisplayPreferences _saved = DisplayPreferences.Default;
    private int _savedLanguage;
    private int _savedTheme;
    private bool _loading;
    private bool _glassPreviewing;

    public PreferencesViewModel(ISettingsService settings, ILocalizer localizer, IThemeService theme)
    {
        _settings = settings;
        _localizer = localizer;
        _theme = theme;
        DateOptions = Enum.GetValues<DateFormatChoice>()
            .Select(choice => $"{Example.ToString(DisplayPreferences.PatternOf(choice), System.Globalization.CultureInfo.InvariantCulture)}  ({DisplayPreferences.PatternOf(choice)})")
            .ToList();
    }

    /// <summary>The date formats to choose from, each shown with an example.</summary>
    public IReadOnlyList<string> DateOptions { get; }

    /// <summary>0 English, 1 Spanish.</summary>
    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    /// <summary>0 System, 1 Light, 2 Dark (same order as <see cref="ThemePreference"/>).</summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    /// <summary>Index into <see cref="DateFormatChoice"/>.</summary>
    [ObservableProperty]
    public partial int DateFormatIndex { get; set; }

    /// <summary>0 24-hour, 1 12-hour.</summary>
    [ObservableProperty]
    public partial int TimeFormatIndex { get; set; }

    /// <summary>0 Monday, 1 Sunday, 2 Saturday.</summary>
    [ObservableProperty]
    public partial int WeekStartIndex { get; set; }

    /// <summary>Frosted slider, 0 to 100 %: how much the glass blurs the background (blur radius, 0 to 30 px).</summary>
    [ObservableProperty]
    public partial double GlassFrost { get; set; } = GlassSettings.DefaultFrostPercent;

    /// <summary>Transparency slider, 0 to 100 %: how much of the background shows through the glass surfaces.</summary>
    [ObservableProperty]
    public partial double GlassTransparency { get; set; } = GlassSettings.DefaultTransparencyPercent;

    public string GlassFrostText => $"{(int)Math.Round(GlassFrost)} %";

    public string GlassTransparencyText => $"{(int)Math.Round(GlassTransparency)} %";

    [ObservableProperty]
    public partial string Preview { get; set; } = string.Empty;

    public bool IsDirty =>
        LanguageIndex != _savedLanguage || ThemeIndex != _savedTheme || Current() != _saved;

    public void Reset()
    {
        _loading = true;
        _saved = _settings.GetPreferences();
        _savedLanguage = _localizer.Language == AppLanguage.Spanish ? 1 : 0;
        _savedTheme = (int)_theme.Preference;
        LanguageIndex = _savedLanguage;
        ThemeIndex = _savedTheme;
        DateFormatIndex = (int)_saved.DateFormat;
        TimeFormatIndex = (int)_saved.TimeFormat;
        WeekStartIndex = (int)_saved.FirstDayOfWeek;
        GlassFrost = _saved.GlassFrostPercent;
        GlassTransparency = _saved.GlassTransparencyPercent;
        _loading = false;
        GlassBrushes.Apply(_saved);
        _glassPreviewing = false;
        RefreshStrings();
        OnPropertyChanged(nameof(IsDirty));
    }

    public void RefreshStrings() => Preview = Current().FormatDateTime(DateTime.Now);

    /// <summary>Saves the preferences, applies the theme and returns the language to switch to (done last, as it rebuilds the screens).</summary>
    public AppLanguage? Apply()
    {
        var preferences = Current();
        _settings.SavePreferences(preferences);
        GlassBrushes.Apply(preferences);
        _glassPreviewing = false;
        if (ThemeIndex != _savedTheme)
        {
            _theme.Apply((ThemePreference)ThemeIndex);
        }

        var language = LanguageIndex != _savedLanguage ? (LanguageIndex == 1 ? AppLanguage.Spanish : AppLanguage.English) : (AppLanguage?)null;

        // What was just saved is the new baseline, so the form is clean and Save changes turns back off.
        _saved = Current();
        _savedLanguage = LanguageIndex;
        _savedTheme = ThemeIndex;
        OnPropertyChanged(nameof(IsDirty));
        return language;
    }

    private DisplayPreferences Current() => new(
        (DateFormatChoice)Math.Clamp(DateFormatIndex, 0, 3),
        (TimeFormatChoice)Math.Clamp(TimeFormatIndex, 0, 1),
        (WeekStart)Math.Clamp(WeekStartIndex, 0, 2),
        GlassSettings.Clamp((int)Math.Round(GlassFrost)),
        GlassSettings.Clamp((int)Math.Round(GlassTransparency)));

    partial void OnLanguageIndexChanged(int value) => Changed();

    partial void OnThemeIndexChanged(int value) => Changed();

    partial void OnDateFormatIndexChanged(int value) => Changed();

    partial void OnTimeFormatIndexChanged(int value) => Changed();

    partial void OnWeekStartIndexChanged(int value) => Changed();

    partial void OnGlassFrostChanged(double value)
    {
        OnPropertyChanged(nameof(GlassFrostText));
        PreviewGlass();
        Changed();
    }

    partial void OnGlassTransparencyChanged(double value)
    {
        OnPropertyChanged(nameof(GlassTransparencyText));
        PreviewGlass();
        Changed();
    }

    /// <summary>The glass follows the sliders while they move, so the effect is seen at once (the pop-up itself is glass too).</summary>
    private void PreviewGlass()
    {
        if (_loading)
        {
            return;
        }

        _glassPreviewing = true;
        GlassBrushes.Apply(Current());
    }

    /// <summary>Called when Settings closes: an unsaved preview goes back to the saved look.</summary>
    public void RevertGlass()
    {
        if (!_glassPreviewing)
        {
            return;
        }

        _glassPreviewing = false;
        GlassBrushes.Apply(_saved);
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsDirty));
        RefreshStrings();
    }
}
