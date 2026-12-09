using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Views.Settings;

public sealed partial class CatalogCard : UserControl
{
    public CatalogCard()
    {
        ViewModel = App.Current.Services.GetRequiredService<CatalogSettingsViewModel>();
        InitializeComponent();
    }

    public CatalogSettingsViewModel ViewModel { get; }

    private void OnLoaded(object sender, RoutedEventArgs e) => ViewModel.Reload();

    private async void OnUpdateNowClick(object sender, RoutedEventArgs e) => await ViewModel.UpdateNowAsync();

    private async void OnAuthenticateClick(object sender, RoutedEventArgs e) => await ViewModel.AuthenticateAsync();

    private void OnMoveUpClick(object sender, RoutedEventArgs e) => Move(sender, -1);

    private void OnMoveDownClick(object sender, RoutedEventArgs e) => Move(sender, 1);

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    // The fixed rows (store name, product) have no name to register twice in the page, so their hover fill is found by Tag.
    private void OnFixedRowPointerEntered(object sender, PointerRoutedEventArgs e) => SetFixedHover(sender, 1);

    private void OnFixedRowPointerExited(object sender, PointerRoutedEventArgs e) => SetFixedHover(sender, 0);

    private static void SetFixedHover(object row, double opacity)
    {
        if (row is Grid grid && grid.Children.OfType<Border>().FirstOrDefault(border => border.Tag as string == "HoverFill") is { } fill)
        {
            fill.Opacity = opacity;
        }
    }

    private void Move(object sender, int direction)
    {
        if ((sender as FrameworkElement)?.DataContext is CatalogLevelRowViewModel row)
        {
            ViewModel.Move(row, direction);
        }
    }
}
