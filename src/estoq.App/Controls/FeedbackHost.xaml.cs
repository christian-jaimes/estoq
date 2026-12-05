using Estoq.App.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Estoq.App.Controls;

/// <summary>Shows the busy pill and the toasts of <see cref="IFeedbackService"/> over the whole window (see ui-implementation.md, "Loading states" and "Toasts").</summary>
public sealed partial class FeedbackHost : UserControl
{
    private const int EntranceMilliseconds = 100;
    private const double EntranceRisePixels = 12;

    public FeedbackHost()
    {
        Feedback = App.Current.Services.GetRequiredService<IFeedbackService>();
        InitializeComponent();
    }

    public IFeedbackService Feedback { get; }

    public static double Shown(bool visible) => visible ? 1 : 0;

    public static Microsoft.UI.Xaml.Visibility ShownVisibility(bool visible) => visible ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    public static Microsoft.UI.Xaml.Visibility HiddenVisibility(bool visible) => visible ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    private void OnDismissClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            Feedback.Dismiss(id);
        }
    }

    /// <summary>A new toast fades in and rises a little, inside the 100 ms motion budget. With system animations off it just appears.</summary>
    private void OnToastLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not UIElement toast || !PopMotion.AnimationsEnabled)
        {
            return;
        }

        var shift = new TranslateTransform { Y = -EntranceRisePixels };
        toast.RenderTransform = shift;
        toast.Opacity = 0;

        var duration = new Duration(TimeSpan.FromMilliseconds(EntranceMilliseconds));
        var easeOut = Motion.EaseOut();
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = duration, EasingFunction = easeOut };
        Storyboard.SetTarget(fade, toast);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var rise = new DoubleAnimation { From = -EntranceRisePixels, To = 0, Duration = duration, EasingFunction = easeOut };
        Storyboard.SetTarget(rise, shift);
        Storyboard.SetTargetProperty(rise, "Y");

        var storyboard = new Storyboard();
        storyboard.Children.Add(fade);
        storyboard.Children.Add(rise);
        storyboard.Completed += (_, _) =>
        {
            toast.Opacity = 1;
            toast.RenderTransform = null;
        };
        storyboard.Begin();
    }
}
