using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Estoq.App.Controls;

/// <summary>
/// The shared KPI row (Dashboard, Inventory, Sales): every child gets the same width and the row always fills the width it is given, so the cards stretch
/// when the sidebar collapses or the window grows. Cards stay on one row while each is at least <see cref="MinItemWidth"/> wide; only below that does the
/// row wrap into balanced rows (for example 5 cards become 3 + 2), still stretched edge to edge. Labels never wrap inside the cards, so the minimum is
/// what keeps the longest label (also in Spanish) on one line.
/// </summary>
public sealed partial class KpiRow : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty =
        DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(KpiRow), new PropertyMetadata(190d, (d, _) => ((KpiRow)d).InvalidateMeasure()));

    public static readonly DependencyProperty SpacingProperty =
        DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(KpiRow), new PropertyMetadata(16d, (d, _) => ((KpiRow)d).InvalidateMeasure()));

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var items = VisibleChildren();
        if (items.Count == 0) return new Size(0, 0);

        var width = double.IsInfinity(availableSize.Width) ? items.Count * MinItemWidth + (items.Count - 1) * Spacing : availableSize.Width;
        var (columns, itemWidth) = Plan(items.Count, width);

        var height = 0d;
        for (var start = 0; start < items.Count; start += columns)
        {
            var rowHeight = 0d;
            for (var i = start; i < Math.Min(start + columns, items.Count); i++)
            {
                items[i].Measure(new Size(itemWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, items[i].DesiredSize.Height);
            }
            height += rowHeight + (start > 0 ? Spacing : 0);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var items = VisibleChildren();
        if (items.Count == 0) return finalSize;

        var (columns, itemWidth) = Plan(items.Count, finalSize.Width);
        var y = 0d;
        for (var start = 0; start < items.Count; start += columns)
        {
            var rowHeight = 0d;
            for (var i = start; i < Math.Min(start + columns, items.Count); i++)
                rowHeight = Math.Max(rowHeight, items[i].DesiredSize.Height);

            for (var i = start; i < Math.Min(start + columns, items.Count); i++)
                items[i].Arrange(new Rect((i - start) * (itemWidth + Spacing), y, itemWidth, rowHeight));

            y += rowHeight + Spacing;
        }
        return finalSize;
    }

    /// <summary>Columns per row and the card width: as few rows as the minimum width allows, cards split evenly across them.</summary>
    private (int Columns, double ItemWidth) Plan(int count, double width)
    {
        var fit = Math.Max(1, (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing)));
        var rows = (int)Math.Ceiling(count / (double)Math.Min(fit, count));
        var columns = (int)Math.Ceiling(count / (double)rows);
        return (columns, Math.Max(0, (width - Spacing * (columns - 1)) / columns));
    }

    private List<UIElement> VisibleChildren() => Children.Where(c => c.Visibility == Visibility.Visible).ToList();
}
