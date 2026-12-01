using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace Estoq.App.Controls;

/// <summary>
/// Accordion motion of a search results dropdown. Set <c>controls:AccordionMotion.IsEnabled="True"</c> on the popup's container <see cref="Border"/>
/// (Controls/SearchLookup does): when the list opens it expands from nothing to the height of its content, and whenever the number of results
/// changes it grows or shrinks to the new content height; rows that stay slide to their new place, new rows fade in, rows that no longer match just leave. 100 ms, ease out, content clipped while it moves. The target height is the content's own
/// natural height (capped by the container's MaxHeight), so the dropdown always fits what is inside. See "Search fields" in docs/technical/ui-implementation.md.
/// </summary>
public static class AccordionMotion
{
    private const int Milliseconds = 70;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(AccordionMotion), new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly ConditionalWeakTable<Border, State> States = [];

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Border border && (bool)e.NewValue)
        {
            border.Loaded += OnLoaded;
            border.Unloaded += OnUnloaded;

            // A dropdown that is not a popup (the POS scan suggestions) stays in the tree and is shown or hidden with Visibility: that is its
            // open and close.
            border.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
            {
                if (!border.IsLoaded)
                {
                    return;
                }

                if (border.Visibility == Visibility.Visible)
                {
                    Open(border);
                }
                else
                {
                    Close(border);
                }
            });
            border.SizeChanged += (_, _) =>
                border.Clip = new RectangleGeometry { Rect = new Rect(0, 0, border.ActualWidth, border.ActualHeight) };
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var border = (Border)sender;
        if (border.Visibility == Visibility.Visible)
        {
            Open(border);
        }
    }

    private static void Open(Border border)
    {
        var state = States.GetOrCreateValue(border);
        state.Stop();
        state.Target = -1;

        // Every time the popup opens it starts closed and expands.
        border.Height = 0;

        if (state.List is null && FindList(border) is { } list)
        {
            state.List = list;
            list.Items.VectorChanged += (_, _) => Schedule(border);
            if (list is ListViewBase rows)
            {
                rows.ContainerContentChanging += OnContainerContentChanging;
            }
        }

        Schedule(border);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e) => Close((Border)sender);

    private static void Close(Border border)
    {
        if (States.TryGetValue(border, out var state))
        {
            state.Stop();
        }

        // Back to automatic height, so the closed popup keeps no stale size.
        border.ClearValue(FrameworkElement.HeightProperty);
    }

    /// <summary>
    /// Row motion: a row that stays while others go (or arrive) slides to its new place in 100 ms (swipe up), a new row fades in, a row that no
    /// longer matches simply leaves. The implicit offset animation is attached only once the row has been laid out, so the first placement
    /// (when the list opens) does not slide.
    /// </summary>
    private static void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer is not { } container || args.InRecycleQueue)
        {
            return;
        }

        AnimateRow(container);
    }

    /// <summary>Re-measures the dropdown and animates its height to the new content height (call after rows were added or removed).</summary>
    public static void Refresh(Border border) => Schedule(border);

    /// <summary>Gives one result row the slide: once it has been laid out, every later change of its position glides there in 70 ms.</summary>
    public static void AnimateRow(FrameworkElement container)
    {
        void Attach(object s, RoutedEventArgs e)
        {
            container.Loaded -= Attach;
            var visual = ElementCompositionPreview.GetElementVisual(container);
            if (visual.ImplicitAnimations is null)
            {
                var compositor = visual.Compositor;
                var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0f), new Vector2(0f, 1f));
                var slide = compositor.CreateVector3KeyFrameAnimation();
                slide.Target = "Offset";
                slide.Duration = TimeSpan.FromMilliseconds(Milliseconds);
                slide.InsertExpressionKeyFrame(1f, "this.FinalValue", ease);
                var animations = compositor.CreateImplicitAnimationCollection();
                animations["Offset"] = slide;
                visual.ImplicitAnimations = animations;
            }
        }

        if (!container.IsLoaded)
        {
            container.Loaded += Attach;
        }
    }

    private static void Schedule(Border border) =>
        border.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () => Recompute(border, tries: 0));

    private static void Recompute(Border border, int tries)
    {
        if (!border.IsLoaded || border.Child is not FrameworkElement child || !States.TryGetValue(border, out var state))
        {
            return;
        }

        var padding = border.Padding;
        var edge = border.BorderThickness;
        // The width the content gets: the container's own fixed width when it has one (SearchLookup sets it), else what it was laid out at.
        var outer = double.IsNaN(border.Width) ? border.ActualWidth : border.Width;
        var width = outer - padding.Left - padding.Right - edge.Left - edge.Right;
        if (width <= 0)
        {
            // Not measured yet (a dropdown that was just made visible): look again after layout, a few times.
            if (tries < 5)
            {
                border.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => Recompute(border, tries + 1));
            }

            return;
        }

        // The content's natural height: measured without the animated height (or a height pinned by the last run) limiting it.
        child.ClearValue(FrameworkElement.HeightProperty);
        child.VerticalAlignment = VerticalAlignment.Top;
        child.Measure(new Size(width, double.PositiveInfinity));
        var target = child.DesiredSize.Height + padding.Top + padding.Bottom + edge.Top + edge.Bottom;
        if (!double.IsInfinity(border.MaxHeight))
        {
            target = Math.Min(target, border.MaxHeight);
        }

        if (Math.Abs(target - state.Target) < 1)
        {
            return;
        }

        state.Target = target;
        var from = state.Stop() ? border.Height : border.Height is var h && !double.IsNaN(h) ? h : border.ActualHeight;

        // The content always has its final (natural) size; the border clips it while it grows, and while it shrinks the rows are already in
        // their final place with only the panel's bottom edge sliding up. (Giving the content the larger of the two heights made the keyboard
        // footer vanish during a shrink and pop back at the end, which looked jumpy.)
        var chrome = padding.Top + padding.Bottom + edge.Top + edge.Bottom;
        child.Height = Math.Max(target - chrome, 0);
        state.Animate(border, from, target, () => child.Height = Math.Max(target - chrome, 0));
    }

    /// <summary>
    /// The results list: the ListView of an AutoSuggestBox popup (found first, so a chip row in the header is never mistaken for it), otherwise
    /// the first plain ItemsControl (POS scan suggestions).
    /// </summary>
    private static ItemsControl? FindList(DependencyObject root) => Find<ListView>(root) ?? Find<ItemsControl>(root);

    private static T? Find<T>(DependencyObject node)
        where T : ItemsControl
    {
        if (node is T match)
        {
            return match;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            if (Find<T>(VisualTreeHelper.GetChild(node, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private sealed class State
    {
        public ItemsControl? List;
        public double Target = -1;
        private EventHandler<object>? _frame;

        /// <summary>
        /// Moves the border's Height from one value to another in <see cref="Milliseconds"/> (ease out), one step per rendered frame. Driven by hand
        /// instead of a Storyboard so it behaves the same inside a popup and can be interrupted at its current height.
        /// </summary>
        public void Animate(Border border, double from, double to, Action done)
        {
            Stop();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            border.Height = from;
            _frame = (_, _) =>
            {
                var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var t = Math.Min(elapsed / Milliseconds, 1d);
                var eased = 1 - Math.Pow(1 - t, 3);
                border.Height = from + (to - from) * eased;
                if (t >= 1)
                {
                    Stop();
                    border.Height = to;
                    done();
                }
            };
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += _frame;
        }

        /// <summary>Stops a running animation where it is; true when one was running.</summary>
        public bool Stop()
        {
            if (_frame is null)
            {
                return false;
            }

            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _frame;
            _frame = null;
            return true;
        }
    }
}
