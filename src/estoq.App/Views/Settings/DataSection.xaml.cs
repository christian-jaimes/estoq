using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Views.Settings;

/// <summary>The Data section of the Settings pop-up (backup and restore). All behaviour lives in <see cref="DataSettingsViewModel"/>.</summary>
public sealed partial class DataSection : UserControl
{
    public DataSection()
    {
        ViewModel = App.Current.Services.GetRequiredService<DataSettingsViewModel>();
        InitializeComponent();
        ViewModel.HeatmapChanged += (_, _) => LayOutHeatmap();
    }

    public DataSettingsViewModel ViewModel { get; }

    private const double HeatGap = 3;
    private const double HeatWeekdayWidth = 32;
    private const double HeatMaxCell = 16;

    private void OnHeatHostSizeChanged(object sender, SizeChangedEventArgs e) => LayOutHeatmap();

    /// <summary>
    /// Sizes the squares so every week of the year fits the width the card has (no scrolling), and lays the month names over the right columns.
    /// The squares are square: the size is the width left after the weekday labels divided by the number of weeks.
    /// </summary>
    private void LayOutHeatmap()
    {
        var weeks = ViewModel.HeatCells.Count / 7;
        if (weeks == 0 || HeatHost.ActualWidth <= 0)
        {
            return;
        }

        var room = HeatHost.ActualWidth - HeatWeekdayWidth - HeatHost.ColumnSpacing;
        var size = Math.Clamp(Math.Floor((room - ((weeks - 1) * HeatGap)) / weeks), 6, HeatMaxCell);

        if (HeatCellRepeater.Layout is UniformGridLayout cells)
        {
            cells.MinItemWidth = size;
            cells.MinItemHeight = size;
        }

        if (HeatWeekdayRepeater.Layout is UniformGridLayout days)
        {
            days.MinItemWidth = HeatWeekdayWidth;
            days.MinItemHeight = size;
        }

        HeatMonthRow.Children.Clear();
        HeatMonthRow.ColumnDefinitions.Clear();
        HeatMonthRow.Width = (weeks * size) + ((weeks - 1) * HeatGap);
        var column = 0;
        foreach (var (name, span) in ViewModel.HeatMonthSpans)
        {
            HeatMonthRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(span, GridUnitType.Star) });
            if (name.Length > 0)
            {
                var label = new TextBlock { Text = name, TextWrapping = TextWrapping.NoWrap, FontSize = 11 };
                label.Style = (Style)Application.Current.Resources["EqSecondaryStyle"];
                Grid.SetColumn(label, column);
                HeatMonthRow.Children.Add(label);
            }

            column++;
        }
    }

    private void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupRowViewModel row)
        {
            ViewModel.AskRestore(row);
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupRowViewModel row)
        {
            ViewModel.AskDelete(row);
        }
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);
}
