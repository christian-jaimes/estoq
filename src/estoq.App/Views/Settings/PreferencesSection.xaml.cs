using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Views.Settings;

/// <summary>The Preferences section of the Settings pop-up. All behaviour lives in <see cref="PreferencesViewModel"/>.</summary>
public sealed partial class PreferencesSection : UserControl
{
    public PreferencesSection()
    {
        ViewModel = App.Current.Services.GetRequiredService<PreferencesViewModel>();
        InitializeComponent();
    }

    public PreferencesViewModel ViewModel { get; }
}
