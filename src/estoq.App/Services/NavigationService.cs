using Estoq.App.Views;
using Estoq.App.Views.MasterData;
using Estoq.App.Views.Movements;
using Estoq.App.Views.Sales;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Estoq.App.Services;

public sealed class NavigationService : INavigationService
{
    private Frame? _frame;

    public AppRoute Current { get; private set; } = AppRoute.Dashboard;

    public event EventHandler<AppRoute>? Navigated;

    public void Initialize(Frame frame) => _frame = frame;

    public void NavigateTo(AppRoute route)
    {
        if (_frame is null)
        {
            throw new InvalidOperationException("Navigation frame has not been initialised.");
        }

        if (route == Current && _frame.Content is not null)
        {
            return;
        }

        var page = route switch
        {
            AppRoute.Dashboard => typeof(DashboardPage),
            AppRoute.Sales => typeof(SalesPage),
            AppRoute.Inventory => typeof(InventoryPage),
            AppRoute.Movements => typeof(MovementsPage),
            AppRoute.MasterData => typeof(MasterDataPage),
            _ => typeof(PlaceholderPage),
        };

        // The built-in entrance slide is long and travels far, which looked harsh. Suppress it and play a soft
        // fade plus a small rise on the new page instead (ease out, inside the screen motion budget).
        _frame.Navigate(page, route, new SuppressNavigationTransitionInfo());
        // Under the shell skeleton the page is not seen yet: no entrance animation to wait out.
        if (App.Current.Services.GetService<ISkeletonService>() is not { IsCovered: true })
        {
            PlayEntrance(_frame.Content as UIElement);
        }

        Current = route;
        Navigated?.Invoke(this, route);
    }

    private const int EntranceMilliseconds = 320;
    private const double EntranceRisePixels = 24;

    // Fade in and rise into place with a XAML storyboard on the page itself. The page starts invisible so it
    // never flashes at full opacity before the animation begins.
    private static void PlayEntrance(UIElement? page)
    {
        if (page is null)
        {
            return;
        }

        var shift = new TranslateTransform { Y = EntranceRisePixels };
        page.RenderTransform = shift;
        page.Opacity = 0;

        var duration = new Duration(TimeSpan.FromMilliseconds(EntranceMilliseconds));
        var easeOut = Estoq.App.Controls.Motion.EaseOut();

        var fade = new DoubleAnimation { From = 0, To = 1, Duration = duration, EasingFunction = easeOut };
        Storyboard.SetTarget(fade, page);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var rise = new DoubleAnimation { From = EntranceRisePixels, To = 0, Duration = duration, EasingFunction = easeOut };
        Storyboard.SetTarget(rise, shift);
        Storyboard.SetTargetProperty(rise, "Y");

        var storyboard = new Storyboard();
        storyboard.Children.Add(fade);
        storyboard.Children.Add(rise);
        storyboard.Completed += (_, _) =>
        {
            page.Opacity = 1;
            page.RenderTransform = null;
        };
        storyboard.Begin();
    }
}
