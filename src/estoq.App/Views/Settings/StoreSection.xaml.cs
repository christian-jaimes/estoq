using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Views.Settings;

/// <summary>The Store section of the Settings pop-up. All behaviour lives in <see cref="StoreSettingsViewModel"/>.</summary>
public sealed partial class StoreSection : UserControl
{
    public StoreSection()
    {
        ViewModel = App.Current.Services.GetRequiredService<StoreSettingsViewModel>();
        InitializeComponent();
    }

    public StoreSettingsViewModel ViewModel { get; }
}
