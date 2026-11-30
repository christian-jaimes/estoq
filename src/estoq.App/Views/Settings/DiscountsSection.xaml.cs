using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Estoq.Core.Roles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Views.Settings;

/// <summary>The Discounts section of the Settings pop-up. All behaviour lives in <see cref="DiscountsSettingsViewModel"/>.</summary>
public sealed partial class DiscountsSection : UserControl
{
    public DiscountsSection()
    {
        ViewModel = App.Current.Services.GetRequiredService<DiscountsSettingsViewModel>();
        InitializeComponent();
    }

    public DiscountsSettingsViewModel ViewModel { get; }

    private void OnToggleActiveClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            ViewModel.ToggleActive(row);
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            ViewModel.Remove(row);
        }
    }

    private void OnRoleClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag } toggle && RowOf(sender) is { } row && Enum.TryParse<UserRole>(tag, out var role))
        {
            ViewModel.SetRole(row, role, toggle.IsChecked == true);
        }
    }

    private void OnNewPercentKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            ViewModel.AddCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    private static DiscountRowViewModel? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as DiscountRowViewModel;
}
