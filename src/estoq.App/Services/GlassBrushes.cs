using Estoq.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.Services;

/// <summary>
/// Applies the Frosted (blur radius) and Transparency (tint opacity) preferences to the frosted glass brushes (<c>EqGlassBrush</c> and <c>EqGlassPopupBrush</c>, one instance per theme dictionary in
/// <c>Themes/Tokens.xaml</c>). Changing the brush properties updates every glass surface at once; no page is rebuilt.
/// </summary>
internal static class GlassBrushes
{
    public static void Apply(DisplayPreferences preferences)
    {
        var tint = GlassSettings.TintOpacity(preferences.GlassTransparencyPercent);
        var blur = GlassSettings.BlurRadius(preferences.GlassFrostPercent);
        var popupTint = GlassSettings.PopupTintOpacity(preferences.GlassTransparencyPercent);
        var surfaceAlpha = (byte)Math.Round(255 * GlassSettings.SurfaceOpacity(preferences.GlassTransparencyPercent));
        var resources = Application.Current.Resources;
        foreach (var brush in Find(resources, "EqGlassBrush"))
        {
            brush.TintOpacity = tint;
            brush.BlurAmount = blur;
        }

        // Pop-ups, dialogs, overlays and detail cards: same glass, tinted more.
        foreach (var brush in Find(resources, "EqGlassPopupBrush"))
        {
            brush.TintOpacity = popupTint;
            brush.BlurAmount = blur;
        }

        // The translucent surface (cards inside pop-ups, small controls) follows the transparency too, within a narrow range.
        foreach (var brush in FindSolid(resources, "EqSurfaceBrush"))
        {
            var color = brush.Color;
            brush.Color = Windows.UI.Color.FromArgb(surfaceAlpha, color.R, color.G, color.B);
        }
    }

    private static IEnumerable<CommunityToolkit.WinUI.Media.AcrylicBrush> Find(ResourceDictionary dictionary, string key) => FindBrushes<CommunityToolkit.WinUI.Media.AcrylicBrush>(dictionary, key, null);

    // Light and Dark only: the High contrast dictionary keeps system colours.
    private static IEnumerable<SolidColorBrush> FindSolid(ResourceDictionary dictionary, string key) => FindBrushes<SolidColorBrush>(dictionary, key, ["Light", "Dark"]);

    private static IEnumerable<T> FindBrushes<T>(ResourceDictionary dictionary, string key, string[]? themes)
        where T : class
    {
        foreach (var (themeKey, theme) in dictionary.ThemeDictionaries)
        {
            if (themes is not null && !themes.Contains(themeKey as string))
            {
                continue;
            }

            if (theme is ResourceDictionary themed && themed.TryGetValue(key, out var value) && value is T brush)
            {
                yield return brush;
            }
        }

        foreach (var merged in dictionary.MergedDictionaries)
        {
            foreach (var brush in FindBrushes<T>(merged, key, themes))
            {
                yield return brush;
            }
        }
    }
}
