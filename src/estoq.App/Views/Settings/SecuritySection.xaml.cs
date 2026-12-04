using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Views.Settings;

/// <summary>The Security section of the Settings pop-up. All behaviour lives in <see cref="SecuritySettingsViewModel"/>.</summary>
public sealed partial class SecuritySection : UserControl
{
    public SecuritySection()
    {
        ViewModel = App.Current.Services.GetRequiredService<SecuritySettingsViewModel>();
        InitializeComponent();
    }

    public SecuritySettingsViewModel ViewModel { get; }
}
