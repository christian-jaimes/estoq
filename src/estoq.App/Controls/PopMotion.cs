using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace Estoq.App.Controls;

/// <summary>The small "pop" of the dashboard's hoverable marks (a stacked bar segment, a brand row, a trendline marker): a quick scale of a <see cref="CompositeTransform"/>.</summary>
internal static class PopMotion
{
    private const int Milliseconds = Motion.UiMilliseconds;

    /// <summary>False when Windows animations are off; every motion of the dashboard then applies its end state at once.</summary>
    public static bool AnimationsEnabled => new UISettings().AnimationsEnabled;

    /// <summary>
    /// Scales the transform to the given size in 100 ms: ease-out when it grows, ease-in-out when it goes back. The change is immediate when the system
    /// turns animations off or <paramref name="animate"/> is false.
    /// </summary>
    public static void Scale(CompositeTransform transform, double scaleX, double scaleY, bool grow, bool animate = true)
    {
        if (!animate || !AnimationsEnabled)
        {
            transform.ScaleX = scaleX;
            transform.ScaleY = scaleY;
            return;
        }

        EasingFunctionBase easing = new QuadraticEase { EasingMode = grow ? EasingMode.EaseOut : EasingMode.EaseInOut };
        var storyboard = new Storyboard();
        foreach (var (property, to) in new[] { (nameof(CompositeTransform.ScaleX), scaleX), (nameof(CompositeTransform.ScaleY), scaleY) })
        {
            var animation = new DoubleAnimation { To = to, Duration = TimeSpan.FromMilliseconds(Milliseconds), EasingFunction = easing };
            Storyboard.SetTarget(animation, transform);
            Storyboard.SetTargetProperty(animation, property);
            storyboard.Children.Add(animation);
        }

        storyboard.Begin();
    }

    /// <summary>Fades an element to the given opacity in the same 100 ms and easing as <see cref="Scale"/> (immediately when animations are off).</summary>
    public static void Fade(UIElement element, double opacity, bool appearing, bool animate = true)
    {
        if (!animate || !AnimationsEnabled)
        {
            element.Opacity = opacity;
            return;
        }

        var animation = new DoubleAnimation
        {
            To = opacity,
            Duration = TimeSpan.FromMilliseconds(Milliseconds),
            EasingFunction = new QuadraticEase { EasingMode = appearing ? EasingMode.EaseOut : EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(animation, element);
        Storyboard.SetTargetProperty(animation, nameof(UIElement.Opacity));
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }
}
