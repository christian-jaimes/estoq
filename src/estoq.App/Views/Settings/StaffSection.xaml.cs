using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Views.Settings;

/// <summary>The Staff section of the Settings pop-up. All behaviour lives in <see cref="StaffSettingsViewModel"/>.</summary>
public sealed partial class StaffSection : UserControl
{
    public StaffSection()
    {
        ViewModel = App.Current.Services.GetRequiredService<StaffSettingsViewModel>();
        InitializeComponent();
    }

    public StaffSettingsViewModel ViewModel { get; }

    private void OnEditClick(object sender, RoutedEventArgs e) => ViewModel.EditCommand.Execute(RowOf(sender));

    /// <summary>Double-clicking a row opens the same edit dialog as the Edit button (only for rows the person may edit).</summary>
    private void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && DetailPanelController.IsInsideButton(source, (DependencyObject)sender))
        {
            return;
        }

        if (RowOf(sender) is { CanManage: true } row)
        {
            ViewModel.EditCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    private static StaffRowViewModel? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as StaffRowViewModel;
}
