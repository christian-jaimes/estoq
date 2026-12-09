using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Views.Settings;

/// <summary>The delete-backup confirmation over the Settings pop-up. All behaviour lives in <see cref="DataSettingsViewModel"/>.</summary>
public sealed partial class BackupDeleteDialog : UserControl
{
    public BackupDeleteDialog()
    {
        ViewModel = App.Current.Services.GetRequiredService<DataSettingsViewModel>();
        InitializeComponent();
        DialogScope.Track(Scrim, () => ViewModel.CancelDeleteCommand.Execute(null));
    }

    public DataSettingsViewModel ViewModel { get; }

    // A click on the dimmed area cancels the dialog; it never reaches the pop-up behind, which would close Settings.
    private void OnScrimTapped(object sender, TappedRoutedEventArgs e)
    {
        ViewModel.CancelDeleteCommand.Execute(null);
        e.Handled = true;
    }

    private void OnCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    // Esc closes only this dialog, not the whole pop-up.
    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ViewModel.CancelDeleteCommand.Execute(null);
        args.Handled = true;
    }
}
