using Estoq.App.ViewModels.MasterData;
using Estoq.Core.MasterData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.UI;

namespace Estoq.App.Views.MasterData;

/// <summary>The add and edit pop-up of the Master data page. All behaviour lives in <see cref="MasterEditorViewModel"/>.</summary>
public sealed partial class MasterEditorDialog : UserControl
{
    public MasterEditorDialog()
    {
        ViewModel = App.Current.Services.GetRequiredService<MasterEditorViewModel>();
        InitializeComponent();
    }

    public MasterEditorViewModel ViewModel { get; }

    // A click on the dimmed area cancels the dialog; a click on the card is not one.
    private void OnScrimTapped(object sender, TappedRoutedEventArgs e)
    {
        ViewModel.CancelCommand.Execute(null);
        e.Handled = true;
    }

    private void OnCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ViewModel.CancelCommand.Execute(null);
        args.Handled = true;
    }

    /// <summary>Opens a colour picker under the swatch button; the picked colour is written to the hex field.</summary>
    private void OnPickColorClick(object sender, RoutedEventArgs e)
    {
        var picker = new ColorPicker
        {
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
            Color = ToColor(MasterDataRules.NormalizeHex(ViewModel.Text1) ?? "#808080"),
        };
        picker.ColorChanged += (_, args) =>
            ViewModel.ApplyPickedColor($"#{args.NewColor.R:X2}{args.NewColor.G:X2}{args.NewColor.B:X2}");

        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
            FlyoutPresenterStyle = (Style)Application.Current.Resources["EqDropdownFlyoutPresenterStyle"],
            Content = picker,
        };
        flyout.ShowAt((FrameworkElement)sender);
    }

    private static Color ToColor(string hex) => Color.FromArgb(
        255,
        Convert.ToByte(hex.Substring(1, 2), 16),
        Convert.ToByte(hex.Substring(3, 2), 16),
        Convert.ToByte(hex.Substring(5, 2), 16));
}
