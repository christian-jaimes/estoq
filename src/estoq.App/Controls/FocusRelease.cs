using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.Controls;

/// <summary>
/// Gives up keyboard focus when the user clicks away from a text input. WinUI keeps focus on a TextBox when the click lands on something that cannot
/// take focus (page background, a card, a label), so the box would keep its gold focus border although the user left it. Attach once on the root
/// element: a press outside the focused text input, its AutoSuggestBox and the results popup moves focus to the root, so the input returns to its
/// rest state (1 px border, text stays). Presses on another focusable control are left alone, that control takes focus itself.
/// </summary>
public static class FocusRelease
{
    public static void Attach(Control root)
    {
        root.IsTabStop = true;
        root.UseSystemFocusVisuals = false;
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => OnPointerPressed(root, e)), true);
    }

    private static void OnPointerPressed(Control root, PointerRoutedEventArgs e)
    {
        if (root.XamlRoot is null || FocusManager.GetFocusedElement(root.XamlRoot) is not Control focused || focused is not (TextBox or PasswordBox))
        {
            return;
        }

        // The press is "inside" when it lands in the focused input or in the AutoSuggestBox that owns it (clear button, results popup).
        var owner = (DependencyObject)focused;
        for (var element = focused as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is AutoSuggestBox or SearchLookup)
            {
                owner = element;
                break;
            }
        }

        for (var element = e.OriginalSource as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, owner))
            {
                return;
            }
        }

        // After the press has been handled: if a focusable control took focus, nothing to do; otherwise the input still has it, so release it.
        root.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (root.XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(root.XamlRoot), focused))
            {
                root.Focus(FocusState.Pointer);
            }
        });
    }
}
