using System.ComponentModel;
using Estoq.App.Controls;
using Estoq.App.ViewModels.Movements;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace Estoq.App.Views.Movements;

public sealed partial class MovementsPage : Page
{
    public MovementsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<MovementsViewModel>();
        InitializeComponent();
        _panel = new DetailPanelController(DetailPanel, DetailTransform);

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        // The view model listens for language changes and navigation requests; release it when the page goes away.
        Unloaded += (_, _) =>
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.Dispose();
        };
    }

    private readonly DetailPanelController _panel;

    /// <summary>The skeleton covers the page while the rows are read (set up before the first frame, so the empty page never shows); the detail panel starts from the loaded selection.</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Skeleton.Load("movements", () =>
        {
            ViewModel.Load();
            _panel.Set(ViewModel.HasSelection, animate: false);
        }, PageContent);
    }

    public MovementsViewModel ViewModel { get; }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MovementsViewModel.HasSelection))
        {
            _panel.Set(ViewModel.HasSelection, animate: true);
        }
    }

    private void OnRowTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MovementRowViewModel row })
        {
            ViewModel.ToggleRow(row);
            e.Handled = true;
        }
    }

    /// <summary>Double click: straight to the sale (a sale movement) or the product (any other type).</summary>
    private void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MovementRowViewModel row })
        {
            ViewModel.OpenRecord(row);
            e.Handled = true;
        }
    }

    /// <summary>A click anywhere that is not a row, a button or the detail closes it.</summary>
    private void OnPageTapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || !_panel.IsClosingTap(source, this))
        {
            return;
        }

        ViewModel.CloseDetailCommand.Execute(null);
    }

    private void OnDateClick(object sender, RoutedEventArgs e) =>
        FilterFlyouts.ShowDateRange((FrameworkElement)sender, ViewModel.Dates, ViewModel.Culture, ViewModel.ApplyDates);

    private void OnSortClick(object sender, RoutedEventArgs e) =>
        FilterFlyouts.ShowOptions((FrameworkElement)sender, ViewModel.SortOptions, ViewModel.SelectedSort, ViewModel.SelectSort);

    private void OnKindClick(object sender, RoutedEventArgs e) =>
        FilterFlyouts.ShowMultiSelect((FrameworkElement)sender, ViewModel.KindValues, ViewModel.SelectedKinds, ViewModel.FiltersChanged);

    private void OnStaffClick(object sender, RoutedEventArgs e) =>
        FilterFlyouts.ShowMultiSelect((FrameworkElement)sender, ViewModel.StaffValues, ViewModel.SelectedStaff, ViewModel.FiltersChanged);

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    private void OnTableViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => LoadMoreIfNeeded();

    private void OnTableSizeChanged(object sender, SizeChangedEventArgs e) => LoadMoreIfNeeded();

    /// <summary>Load on scroll: adds the next batch while the end of the table is near, or the rows do not fill the view yet.</summary>
    private void LoadMoreIfNeeded() => TableLazyLoad.LoadMoreIfNeeded(TableScroll, () => ViewModel.HasMore, ViewModel.LoadMore);
}
