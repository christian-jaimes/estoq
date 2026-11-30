using Estoq.App.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Estoq.App.Controls;

/// <summary>
/// The one keyboard-shortcut hint of the app. Put <c>controls:ShortcutHint.Key="F2"</c> on the control that the key triggers (an action button, the search
/// box) and a small badge floats under it (above it when there is no room below) for three seconds, then fades out in 100 ms. Each hint shows once per
/// login: it comes back only after the next sign-in, never when a page opens again or refreshes. Hints never sit inside a component, take no layout space
/// and never take clicks. See "Shortcut hints" in docs/technical/ui-implementation.md.
/// </summary>
public static class ShortcutHint
{
    /// <summary>Key text shown in the badge ("F2", "Ctrl+Enter"). Empty means no hint.</summary>
    public static readonly DependencyProperty KeyProperty =
        DependencyProperty.RegisterAttached("Key", typeof(string), typeof(ShortcutHint), new PropertyMetadata(string.Empty, OnKeyChanged));

    /// <summary>
    /// Names the control for the once-per-login rule, for example "shell-new-sale". Two controls with the same key but different ids (the header New sale
    /// button and the one on the Sales page) each get their own hint. Falls back to the element name.
    /// </summary>
    public static readonly DependencyProperty IdProperty =
        DependencyProperty.RegisterAttached("Id", typeof(string), typeof(ShortcutHint), new PropertyMetadata(string.Empty));

    private const int VisibleMilliseconds = 3000;
    private const int FadeMilliseconds = 100;

    // Wait for sign-in and pop-up slide animations to settle before measuring where the target is.
    private const int SettleMilliseconds = 300;
    private const double Gap = 0;
    private const double HintOpacity = 0.85;
    private const double EdgeMargin = 8;

    private static readonly HashSet<string> Shown = [];
    private static readonly Dictionary<FrameworkElement, DispatcherQueueTimer> Pending = [];
    private static readonly Dictionary<FrameworkElement, Popup> Active = [];
    private static SessionUser? _session;

    public static string GetKey(DependencyObject element) => (string)element.GetValue(KeyProperty);

    public static void SetKey(DependencyObject element, string value) => element.SetValue(KeyProperty, value);

    public static string GetId(DependencyObject element) => (string)element.GetValue(IdProperty);

    public static void SetId(DependencyObject element, string value) => element.SetValue(IdProperty, value);

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.Loaded -= OnLoaded;
        element.Unloaded -= OnUnloaded;
        element.SizeChanged -= OnSizeChanged;
        if (string.IsNullOrEmpty((string?)e.NewValue))
        {
            return;
        }

        element.Loaded += OnLoaded;
        element.Unloaded += OnUnloaded;
        element.SizeChanged += OnSizeChanged;
        if (element.IsLoaded)
        {
            Schedule(element);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Schedule((FrameworkElement)sender);

    // A control inside a hidden pop-up gets its size when the pop-up opens: that is the moment its hint is due.
    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Schedule((FrameworkElement)sender);

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if (Pending.Remove(element, out var timer))
        {
            timer.Stop();
        }

        if (Active.Remove(element, out var popup))
        {
            popup.IsOpen = false;
        }
    }

    private static string HintId(FrameworkElement element)
    {
        var id = GetId(element);
        if (id.Length == 0)
        {
            id = element.Name.Length > 0 ? element.Name : element.GetType().Name;
        }

        return $"{GetKey(element)}|{id}";
    }

    private static bool IsDue(FrameworkElement element)
    {
        // A new sign-in is a new login: every hint is due again.
        var user = AppServices.Get<ISessionService>().CurrentUser;
        if (user is null)
        {
            return false;
        }

        if (!ReferenceEquals(user, _session))
        {
            _session = user;
            Shown.Clear();
        }

        return !Shown.Contains(HintId(element));
    }

    private static void Schedule(FrameworkElement element)
    {
        if (Pending.ContainsKey(element) || Active.ContainsKey(element) || !IsDue(element))
        {
            return;
        }

        var timer = element.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(SettleMilliseconds);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Pending.Remove(element);
            Present(element);
        };
        Pending[element] = timer;
        timer.Start();
    }

    private static bool IsShowing(FrameworkElement element)
    {
        if (!element.IsLoaded || element.XamlRoot is null || element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return false;
        }

        for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement ui && (ui.Visibility != Visibility.Visible || ui.Opacity <= 0))
            {
                return false;
            }
        }

        return true;
    }

    private static void Present(FrameworkElement element)
    {
        // Not on screen yet (a hidden pop-up or page): it is tried again when the control gets its size.
        if (!IsDue(element) || !IsShowing(element))
        {
            return;
        }

        Shown.Add(HintId(element));

        var badge = new ShortcutHintBadge { Key = GetKey(element), RequestedTheme = element.ActualTheme, Opacity = 0 };
        var popup = new Popup { XamlRoot = element.XamlRoot, Child = badge, IsLightDismissEnabled = false, IsHitTestVisible = false };
        badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = badge.DesiredSize;
        var root = element.XamlRoot.Size;
        var origin = element.TransformToVisual(null).TransformPoint(new Point(0, 0));

        // Under the control, centred on it and kept inside the window; above it when there is no room below.
        var x = origin.X + ((element.ActualWidth - size.Width) / 2);
        x = Math.Max(EdgeMargin, Math.Min(x, root.Width - size.Width - EdgeMargin));
        var y = origin.Y + element.ActualHeight + Gap;
        if (y + size.Height > root.Height - EdgeMargin)
        {
            y = origin.Y - size.Height - Gap;
        }

        popup.HorizontalOffset = x;
        popup.VerticalOffset = y;
        popup.IsOpen = true;
        Active[element] = popup;
        PopMotion.Fade(badge, HintOpacity, appearing: true);

        var hold = element.DispatcherQueue.CreateTimer();
        hold.Interval = TimeSpan.FromMilliseconds(VisibleMilliseconds);
        hold.IsRepeating = false;
        hold.Tick += (_, _) =>
        {
            hold.Stop();
            PopMotion.Fade(badge, 0, appearing: false);
            var close = element.DispatcherQueue.CreateTimer();
            close.Interval = TimeSpan.FromMilliseconds(FadeMilliseconds + 20);
            close.IsRepeating = false;
            close.Tick += (_, _) =>
            {
                close.Stop();
                popup.IsOpen = false;
                Active.Remove(element);
            };
            close.Start();
        };
        hold.Start();
    }
}
