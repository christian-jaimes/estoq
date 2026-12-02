using Microsoft.UI.Xaml;

namespace Estoq.App.Views.Movements;

/// <summary>Function bindings for the Movements page (x:Bind functions must be static).</summary>
public static class MovementsBindings
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Hidden(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
