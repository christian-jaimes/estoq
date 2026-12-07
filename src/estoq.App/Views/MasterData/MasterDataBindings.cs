using Microsoft.UI.Xaml;

namespace Estoq.App.Views.MasterData;

/// <summary>Function bindings for the Master data page (x:Bind functions must be static).</summary>
public static class MasterDataBindings
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The name fills the row when the kind has no code field beside it.</summary>
    public static int NameSpan(bool showCode) => showCode ? 1 : 2;

    public static Visibility Hidden(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Colors show their first field beside the swatch button, so the generic field hides for them.</summary>
    public static Visibility VisibleUnlessColor(bool show, bool isColor) => show && !isColor ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility VisibleWhenText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>A delete button is dimmed (not disabled, so it can still explain itself) while something uses the record.</summary>
    public static double DimUnlessAllowed(bool allowed) => allowed ? 1 : 0.4;

    /// <summary>The arrows are dimmed at the ends of a product type's sizes.</summary>
    public static double DimUnlessEnabled(bool enabled) => enabled ? 1 : 0.3;
}
