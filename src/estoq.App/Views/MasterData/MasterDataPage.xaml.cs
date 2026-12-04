using System.ComponentModel;
using Estoq.App.Controls;
using Estoq.App.Services;
using Estoq.App.ViewModels.MasterData;
using Estoq.Core.Feedback;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace Estoq.App.Views.MasterData;

public sealed partial class MasterDataPage : Page
{
    public MasterDataPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<MasterDataViewModel>();
        InitializeComponent();
        _panel = new DetailPanelController(DetailPanel, DetailTransform);

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private readonly DetailPanelController _panel;

    public MasterDataViewModel ViewModel { get; }

    /// <summary>The skeleton covers the page while the counts and the first rows are read.</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Skeleton.Load("master-data", () =>
        {
            ViewModel.Load();
            _panel.Set(ViewModel.HasSelection, animate: false);
        }, PageContent);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MasterDataViewModel.HasSelection))
        {
            _panel.Set(ViewModel.HasSelection, animate: true);
        }
    }

    private void OnBandClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MasterBandViewModel band })
        {
            ViewModel.SelectBandCommand.Execute(band);
        }
    }

    private static bool IsInsideButton(object? source, DependencyObject row)
    {
        for (var node = source as DependencyObject; node is not null && !ReferenceEquals(node, row); node = VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A click on a row opens its detail; a click on one of its buttons does not count as a row click.</summary>
    private void OnRowTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MasterRowViewModel row } element && !IsInsideButton(e.OriginalSource, element))
        {
            ViewModel.ToggleRow(row);
            e.Handled = true;
        }
    }

    /// <summary>A double click opens the edit pop-up.</summary>
    private void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MasterRowViewModel row } element && !IsInsideButton(e.OriginalSource, element))
        {
            ViewModel.EditRow(row);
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

    private void OnSortClick(object sender, RoutedEventArgs e) =>
        FilterFlyouts.ShowOptions((FrameworkElement)sender, ViewModel.SortOptions, ViewModel.SelectedSort, ViewModel.SelectSort);

    private void OnStatusClick(object sender, RoutedEventArgs e) =>
        FilterFlyouts.ShowOptions((FrameworkElement)sender, ViewModel.StatusOptions, ViewModel.SelectedStatus, ViewModel.SelectStatus);

    private void OnParentClick(object sender, RoutedEventArgs e) =>
        FilterFlyouts.ShowMultiSelect((FrameworkElement)sender, ViewModel.ParentValues, ViewModel.SelectedParents, ViewModel.FiltersChanged);

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    private void OnTableViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => LoadMoreIfNeeded();

    private void OnTableSizeChanged(object sender, SizeChangedEventArgs e) => LoadMoreIfNeeded();

    private void LoadMoreIfNeeded() => TableLazyLoad.LoadMoreIfNeeded(TableScroll, () => ViewModel.HasMore, ViewModel.LoadMore);

    // Size order arrows

    private void OnMoveUpClick(object sender, RoutedEventArgs e) => Move(sender, -1);

    private void OnMoveDownClick(object sender, RoutedEventArgs e) => Move(sender, 1);

    private void Move(object sender, int direction)
    {
        if (sender is FrameworkElement { DataContext: MasterRowViewModel row } && (direction < 0 ? row.CanMoveUp : row.CanMoveDown))
        {
            ViewModel.MoveSize(row, direction);
        }
    }

    // Delete: a record in use explains why it cannot go; otherwise the person confirms first.

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MasterRowViewModel row } anchor)
        {
            AskToRemove(row, anchor);
        }
    }

    private void OnDetailRemoveClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } row)
        {
            AskToRemove(row, (FrameworkElement)sender);
        }
    }

    private void AskToRemove(MasterRowViewModel row, FrameworkElement anchor)
    {
        if (!row.CanRemove)
        {
            UserFeedback.Show(ToastKind.Warning, row.RemoveToolTip);
            return;
        }

        var resources = Application.Current.Resources;
        var cancel = new Button { Style = (Style)resources["EqSecondaryButtonStyle"], Content = ViewModel.CancelLabel };
        var delete = new Button { Style = (Style)resources["EqPrimaryButtonStyle"], Content = ViewModel.DeleteLabel };
        var content = new StackPanel { Spacing = 12, Width = 280 };
        content.Children.Add(new TextBlock { Text = ViewModel.DeleteTitle(row), Style = (Style)resources["EqCardTitleStyle"], FontSize = 16, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = ViewModel.DeleteBody, Style = (Style)resources["EqSecondaryStyle"], TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(delete);
        content.Children.Add(buttons);

        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
            FlyoutPresenterStyle = (Style)resources["EqDropdownFlyoutPresenterStyle"],
            Content = content,
        };
        cancel.Click += (_, _) => flyout.Hide();
        delete.Click += (_, _) =>
        {
            flyout.Hide();
            ViewModel.Remove(row);
        };
        flyout.ShowAt(anchor);
    }
}
