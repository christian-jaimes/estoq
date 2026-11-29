using System.ComponentModel;
using Estoq.App.Controls;
using Estoq.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace Estoq.App.Views;

public sealed partial class DashboardPage : Page
{
    // Measured sizes in device-independent pixels: a brand row is its name line plus the 8 px bar (34), 12 px apart.
    private const double BrandRowHeight = 34;
    private const double BrandRowGap = 12;
    private const int MostRows = 5;

    public DashboardPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<DashboardViewModel>();
        InitializeComponent();
        SalesChart.AxisFormat = ViewModel.AxisFormat;
        // Each list shows as many rows as fit its card, so nothing is cut off and the page never scrolls.
        BrandsHost.SizeChanged += (_, e) =>
        {
            ClipToSize(BrandsHost);
            ViewModel.SetBrandRowLimit(RowsThatFit(e.NewSize.Height + BrandRowGap, 0, BrandRowHeight + BrandRowGap));
        };
        LegendHost.SizeChanged += (_, _) => ClipToSize(LegendHost);
        StockBar.SegmentInvoked += (_, segment) => ViewModel.SelectType(segment.Key);
        SalesChart.PointInvoked += (_, index) => ViewModel.SelectTimeBucket(index);
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            PlaceLegend();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    public DashboardViewModel ViewModel { get; }

    /// <summary>Reads the figures again each time the page is opened, so a sale rung up since shows and a change of signed-in role takes effect.</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.ResetFilters();
        ViewModel.Refresh();
        PlaceRows();
        PlaceLegend();
    }

    private void OnDateClick(object sender, RoutedEventArgs e)
    {
        var flyout = new Flyout
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterStyle = (Style)Application.Current.Resources["EqDateRangeFlyoutStyle"],
        };

        // Two months need about 840 px from the button's left edge; in a narrower window show one month instead of clipping.
        var anchor = (FrameworkElement)sender;
        var left = anchor.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
        var compact = left + 840 + 24 > anchor.XamlRoot.Size.Width;

        flyout.Content = new DateRangePicker(
            ViewModel.Dates,
            DateOnly.FromDateTime(DateTime.Today),
            ViewModel.Culture,
            ViewModel.ApplyDates,
            compact,
            flyout.Hide);
        flyout.ShowAt(anchor);
    }

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ViewModel.HasFilters)
        {
            args.Handled = true;
            ViewModel.ClearAllFilters();
        }
    }

    private void OnClearAllFilters(object sender, RoutedEventArgs e) => ViewModel.ClearAllFilters();

    private void OnRemoveFilter(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string dimension })
        {
            ViewModel.ClearFilter(dimension);
        }
    }

    private void OnBrandTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string brand })
        {
            ViewModel.SelectBrand(brand);
            e.Handled = true;
        }
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    /// <summary>A tap on empty space clears every filter; a tap on a control, the bar or a legend entry does not (those handle their own taps).</summary>
    private void OnPageTapped(object sender, TappedRoutedEventArgs e)
    {
        if (ViewModel.HasFilters && !IsInteractive(e.OriginalSource as DependencyObject))
        {
            ViewModel.ClearAllFilters();
        }
    }

    private static bool IsInteractive(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is ButtonBase or StackedBar or AreaChart or TextBox or ComboBox or ToggleSwitch or ScrollBar)
            {
                return true;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    private void OnLegendTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string key })
        {
            ViewModel.SelectType(key);
            e.Handled = true;
        }
    }

    private void OnLegendPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Grid row)
        {
            row.Background = Services.ThemeBrushes.Get(row, "EqHoverFillBrush");
        }
    }

    private void OnLegendPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Grid row)
        {
            row.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.ShowCharts))
        {
            PlaceRows();
        }
    }

    /// <summary>A cashier sees no charts: the charts row gets no height and the low-stock card takes all the room.</summary>
    private void PlaceRows() => ChartsRow.Height = ViewModel.ShowCharts ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

    /// <summary>The legend uses one to three columns; the columns and dividers it does not use get no width, so the others share the card.</summary>
    private void PlaceLegend()
    {
        var columns = ViewModel.LegendColumns;
        LegendDivider1.Width = columns >= 2 ? new GridLength(1) : new GridLength(0);
        LegendSecond.Width = columns >= 2 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        LegendDivider2.Width = columns >= 3 ? new GridLength(1) : new GridLength(0);
        LegendThird.Width = columns >= 3 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }

    private static int RowsThatFit(double available, double reserved, double rowHeight, int most = MostRows) =>
        Math.Clamp((int)Math.Floor((available - reserved) / rowHeight), 1, most);

    private static void ClipToSize(FrameworkElement element) =>
        element.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight) };
}
