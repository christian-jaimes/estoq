using Estoq.App.ViewModels.Setup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Views.Setup;

public sealed partial class PreferencesStepView : UserControl
{
    public PreferencesStepView()
    {
        ViewModel = App.Current.Services.GetRequiredService<SetupWizardViewModel>().Preferences;
        InitializeComponent();
    }

    public PreferencesStepViewModel ViewModel { get; }
}
