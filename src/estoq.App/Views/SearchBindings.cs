using Microsoft.UI.Xaml;

namespace Estoq.App.Views;

/// <summary>Function bindings for the top bar search results (x:Bind functions must be static).</summary>
public static class SearchBindings
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
