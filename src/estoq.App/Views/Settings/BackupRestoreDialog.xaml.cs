using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

namespace Estoq.App.Views.Settings;

/// <summary>The restore-backup confirmation over the Settings pop-up. All behaviour lives in <see cref="DataSettingsViewModel"/>.</summary>
public sealed partial class BackupRestoreDialog : UserControl
{
    public BackupRestoreDialog()
    {
        ViewModel = App.Current.Services.GetRequiredService<DataSettingsViewModel>();
        InitializeComponent();
        DialogScope.Track(Scrim, () => ViewModel.CancelRestoreCommand.Execute(null));
        Loaded += (_, _) => ViewModel.PropertyChanged += OnViewModelChanged;
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelChanged;
    }

    private const double FormWidth = 460;
    private const double ProgressWidth = 380;

    // The card morphs between the confirmation form and the smaller progress pop-up: width eases over 100 ms while the new content fades in.
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DataSettingsViewModel.IsRestoreRunning))
        {
            return;
        }

        var running = ViewModel.IsRestoreRunning;
        var incoming = running ? ProgressPanel : FormPanel;
        incoming.Opacity = 0;
        DispatcherQueue.TryEnqueue(() => incoming.Opacity = 1);

        var width = new DoubleAnimation
        {
            To = running ? ProgressWidth : FormWidth,
            Duration = TimeSpan.FromMilliseconds(Estoq.App.Controls.Motion.UiMilliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(width, DialogCard);
        Storyboard.SetTargetProperty(width, "Width");
        var storyboard = new Storyboard();
        storyboard.Children.Add(width);
        storyboard.Begin();
    }

    public DataSettingsViewModel ViewModel { get; }

    // A click on the dimmed area cancels the dialog; it never reaches the pop-up behind, which would close Settings.
    private void OnScrimTapped(object sender, TappedRoutedEventArgs e)
    {
        if (!ViewModel.IsRestoreRunning)
        {
            ViewModel.CancelRestoreCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void OnCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    // Esc closes only this dialog, not the whole pop-up.
    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ViewModel.CancelRestoreCommand.Execute(null);
        args.Handled = true;
    }
}
