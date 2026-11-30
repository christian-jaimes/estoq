using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Controls;

/// <summary>The pill that <see cref="ShortcutHint"/> floats next to a control: the key text only.</summary>
public sealed partial class ShortcutHintBadge : UserControl
{
    public ShortcutHintBadge()
    {
        InitializeComponent();
    }

    /// <summary>The key shown, for example "F2" or "Ctrl+Enter".</summary>
    public string Key
    {
        get => KeyText.Text;
        set => KeyText.Text = value;
    }
}
