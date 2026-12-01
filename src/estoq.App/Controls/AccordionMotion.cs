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
/// (EqAutoSuggestBoxStyle does): when the list opens it expands from nothing to the height of its content, and whenever the number of results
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
            border.SizeChanged += (_, _) =>
                border.Clip = new RectangleGeometry { Rect = new Rect(0, 0, border.ActualWidth, border.ActualHeight) };
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var border = (Border)sender;
        var state = States.GetOrCreateValue(border);
        state.Stop();
        state.Target = -1;

        // Every time the popup opens it starts closed and expands.
        border.Height = 0;

        if (state.List is null && FindList(border) is { } list)
        {
            state.List = list;
            list.Items.VectorChanged += (_, _) => Schedule(border);
            list.ContainerContentChanging += OnContainerContentChanging;
        }

        Schedule(border);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        var border = (Border)sender;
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
        border.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () => Recompute(border, retry: true));

    private static void Recompute(Border border, bool retry)
    {
        if (!border.IsLoaded || border.Child is not FrameworkElement child || !States.TryGetValue(border, out var state))
        {
            return;
        }

        var padding = border.Padding;
        var edge = border.BorderThickness;
        var width = border.ActualWidth - padding.Left - padding.Right - edge.Left - edge.Right;
        if (width <= 0)
        {
            // Not measured yet: look again once.
            if (retry)
            {
                border.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () => Recompute(border, retry: false));
            }

            return;
        }

        // The content's natural height: measured without the animated height limiting it.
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
        var from = state.Stop() ? border.ActualHeight : border.Height is var h && !double.IsNaN(h) ? h : border.ActualHeight;

        var animation = new DoubleAnimation
        {
            From = from,
            To = target,
            Duration = new Duration(TimeSpan.FromMilliseconds(Milliseconds)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(animation, border);
        Storyboard.SetTargetProperty(animation, "Height");
        var board = new Storyboard();
        board.Children.Add(animation);
        board.Completed += (_, _) =>
        {
            if (!ReferenceEquals(state.Board, board))
            {
                return;
            }

            board.Stop();
            state.Board = null;
            border.Height = target;
        };
        state.Board = board;
        board.Begin();
    }

    private static ListView? FindList(DependencyObject node)
    {
        if (node is ListView list)
        {
            return list;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            if (FindList(VisualTreeHelper.GetChild(node, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private sealed class State
    {
        public Storyboard? Board;
        public ListView? List;
        public double Target = -1;

        /// <summary>Stops a running animation; true when one was running.</summary>
        public bool Stop()
        {
            if (Board is null)
            {
                return false;
            }

            var board = Board;
            Board = null;
            board.Stop();
            return true;
        }
    }
}
