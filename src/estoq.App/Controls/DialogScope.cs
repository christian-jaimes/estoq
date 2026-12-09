using Microsoft.UI.Xaml;

namespace Estoq.App.Controls;

/// <summary>
/// Esc closes the topmost dialog first, never the pop-up behind it. A dialog over a pop-up registers itself while it is visible
/// (<see cref="Track"/>); the shell's pop-up close (Esc, X) asks <see cref="TryCloseTop"/> before it closes anything. This works wherever the focus is,
/// unlike a keyboard accelerator scoped to the dialog card, which only fires while the focus is inside the card.
/// </summary>
internal static class DialogScope
{
    private static readonly List<Action> Open = [];

    /// <summary>Keeps <paramref name="close"/> registered while <paramref name="scrim"/> (the dialog's root) is visible.</summary>
    public static void Track(FrameworkElement scrim, Action close)
    {
        void Sync()
        {
            Open.Remove(close);
            if (scrim.Visibility == Visibility.Visible)
            {
                Open.Add(close);
            }
        }

        scrim.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Sync());
        scrim.Unloaded += (_, _) => Open.Remove(close);
        Sync();
    }

    /// <summary>Closes the topmost open dialog; false when none is open.</summary>
    public static bool TryCloseTop()
    {
        if (Open.Count == 0)
        {
            return false;
        }

        Open[^1]();
        return true;
    }
}
