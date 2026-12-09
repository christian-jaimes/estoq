using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.Controls;

/// <summary>
/// Esc closes the topmost dialog first, never the pop-up behind it. A dialog over a pop-up registers itself while it is visible
/// (<see cref="Track"/>); the shell's pop-up close (Esc, X) asks <see cref="TryCloseTop"/> before it closes anything. This works wherever the focus is,
/// unlike a keyboard accelerator scoped to the dialog card, which only fires while the focus is inside the card.
/// </summary>
internal static class DialogScope
{
    private static readonly List<(FrameworkElement Scrim, Action Close)> Open = [];

    /// <summary>Keeps <paramref name="close"/> registered while <paramref name="scrim"/> (the dialog's root) is visible.</summary>
    public static void Track(FrameworkElement scrim, Action close)
    {
        void Sync()
        {
            Open.RemoveAll(entry => ReferenceEquals(entry.Scrim, scrim));
            if (scrim.Visibility == Visibility.Visible)
            {
                Open.Add((scrim, close));
            }
        }

        scrim.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Sync());
        scrim.Unloaded += (_, _) => Open.RemoveAll(entry => ReferenceEquals(entry.Scrim, scrim));
        Sync();
    }

    /// <summary>
    /// Closes the topmost dialog that is really on screen; false when none is. A dialog whose own flag is still set but whose pop-up has been
    /// closed or switched (for example with an F key) is hidden with it: it must not swallow the X and Close buttons, which then did nothing.
    /// </summary>
    public static bool TryCloseTop()
    {
        for (var i = Open.Count - 1; i >= 0; i--)
        {
            var (scrim, close) = Open[i];
            if (IsShowing(scrim))
            {
                close();
                return true;
            }
        }

        return false;
    }

    private static bool IsShowing(FrameworkElement scrim)
    {
        if (scrim.XamlRoot is null || !scrim.IsLoaded)
        {
            return false;
        }

        for (DependencyObject? node = scrim; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement { Visibility: Visibility.Collapsed })
            {
                return false;
            }
        }

        return true;
    }
}
