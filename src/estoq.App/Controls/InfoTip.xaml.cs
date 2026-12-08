using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Controls;

/// <summary>
/// The shared information icon (i). Put it beside the title of whatever it explains and set <see cref="Text"/> from Strings.resx (EN + ES): the
/// explanation shows as a tooltip on hover, instead of a hint line under the control. With empty text the icon is hidden. See "Info tips" in
/// docs/technical/ui-implementation.md.
/// </summary>
public sealed partial class InfoTip : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(InfoTip), new PropertyMetadata(string.Empty, (d, _) => ((InfoTip)d).Apply()));

    public InfoTip()
    {
        InitializeComponent();
        Apply();
    }

    /// <summary>The explanation shown in the tooltip.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private void Apply()
    {
        Body.Text = Text;
        Visibility = string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(Icon, Text);
    }
}
