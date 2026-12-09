using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Views.Settings;

/// <summary>The backing-up pop-up over the Settings pop-up. All behaviour lives in <see cref="DataSettingsViewModel"/>.</summary>
public sealed partial class BackupProgressDialog : UserControl
{
    public BackupProgressDialog()
    {
        ViewModel = App.Current.Services.GetRequiredService<DataSettingsViewModel>();
        InitializeComponent();
        DialogScope.Track(Scrim, () => ViewModel.CancelBackupCommand.Execute(null));
    }

    public DataSettingsViewModel ViewModel { get; }

    // A click on the dimmed area is swallowed: it must neither stop the backup nor reach the pop-up behind, which would close Settings.
    private void OnScrimTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    private void OnCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    // Esc asks the backup to stop, like the Cancel button.
    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ViewModel.CancelBackupCommand.Execute(null);
        args.Handled = true;
    }
}
