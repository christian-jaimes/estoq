using System.Globalization;
using Estoq.App.ViewModels;
using Estoq.Core.Sales;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Estoq.App.Controls;

/// <summary>
/// The standard filter-bar dropdowns (docs/technical/ui-implementation.md, "Menus and dropdown lists"), shared by Inventory and Sales:
/// a multi-select checkbox list with a search field, and a single-choice menu used for sorting.
/// </summary>
public static class FilterFlyouts
{
    /// <summary>Flyout presenter padding (8 + 8) plus border (1 + 1), subtracted from the content width so the open list is exactly as wide as its trigger.</summary>
    private const double PresenterChrome = 18;

    /// <summary>Opens a multi-select dropdown right below <paramref name="anchor"/>, as wide as the anchor, with a search field and a scrolling checkbox list.</summary>
    public static void ShowMultiSelect(FrameworkElement anchor, IReadOnlyList<string> values, ISet<string> selected, Action changed)
    {
        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterStyle = (Style)Application.Current.Resources["EqDropdownFlyoutPresenterStyle"],
            Content = new MultiSelectList(values, selected, changed) { Width = Math.Max(anchor.ActualWidth, 220) - PresenterChrome },
        };
        flyout.ShowAt(anchor);
    }

    /// <summary>Opens the shared date range picker under <paramref name="anchor"/> (Dashboard, Sales and Movements).</summary>
    public static void ShowDateRange(FrameworkElement anchor, DateRange? current, CultureInfo culture, Action<DateRange?> apply)
    {
        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterStyle = (Style)Application.Current.Resources["EqDateRangeFlyoutStyle"],
        };
        flyout.Content = new DateRangePicker(current, DateOnly.FromDateTime(DateTime.Today), culture, apply, flyout.Hide);
        flyout.ShowAt(anchor);
    }

    /// <summary>Shows a menu of choices under <paramref name="anchor"/>, with the current one ticked.</summary>
    public static void ShowOptions(FrameworkElement anchor, IReadOnlyList<FilterOption> options, string? selected, Action<string?> choose)
    {
        // The open list is at least as wide as its trigger and lines up with its left edge.
        var presenterStyle = new Style(typeof(MenuFlyoutPresenter))
        {
            BasedOn = (Style)Application.Current.Resources["EqMenuFlyoutPresenterStyle"],
        };
        presenterStyle.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, anchor.ActualWidth));
        var menu = new MenuFlyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
            MenuFlyoutPresenterStyle = presenterStyle,
        };
        foreach (var option in options)
        {
            var item = new ToggleMenuFlyoutItem { Text = option.Label, IsChecked = option.Value == selected };
            var value = option.Value;
            item.Click += (_, _) => choose(value);
            menu.Items.Add(item);
        }

        menu.ShowAt(anchor);
    }
}
