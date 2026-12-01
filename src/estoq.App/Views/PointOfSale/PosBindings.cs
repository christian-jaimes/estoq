using Microsoft.UI.Xaml;

namespace Estoq.App.Views.PointOfSale;

/// <summary>Function bindings for the point of sale view (x:Bind functions must be static).</summary>
public static class PosBindings
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static bool Not(bool value) => !value;

    /// <summary>Full strength when the control works, dimmed like every disabled button when it does not.</summary>
    public static double DisabledOpacity(bool isEnabled) => isEnabled ? 1d : 0.4d;

    /// <summary>1 for the layer that is showing, 0 for the others; paired with a 100 ms opacity transition so labels cross-fade.</summary>
    public static double Fade(bool isShown) => isShown ? 1d : 0d;

    public static Visibility Hidden(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
