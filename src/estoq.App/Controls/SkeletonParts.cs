using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.Controls;

/// <summary>
/// The pieces every skeleton is made of (docs/technical/ui-implementation.md, "Skeleton screens"): quiet blocks from <c>EqSkeletonBlockStyle</c>
/// laid out like the real thing, with plain card surfaces (<c>EqCardStyle</c>, no blur: a skeleton pulses and sits over a blocked UI thread, so it must stay cheap to draw) and the real table header, footer and banding around them. Colours come from tokens only.
/// Each page skeleton is a short composition of these, built when the skeleton is first shown and dropped when it hides.
/// </summary>
internal static class SkeletonParts
{
    private const double HeaderHeight = 44;

    private static readonly double[] CellWidths = [110, 72, 92, 60, 84, 52, 72, 60];

    private static Style Res(string key) => (Style)Application.Current.Resources[key];

    public static Border Block(double width, double height = 12) =>
        new() { Style = Res("EqSkeletonBlockStyle"), Width = width, Height = height };

    /// <summary>A block as wide as the space it is given.</summary>
    public static Border Bar(double height = 12)
    {
        var bar = new Border { Style = Res("EqSkeletonBlockStyle"), Height = height };
        bar.HorizontalAlignment = HorizontalAlignment.Stretch;
        return bar;
    }

    public static Border Pill(double width, double height = 36) =>
        new() { Style = Res("EqSkeletonPillStyle"), Width = width, Height = height };

    public static Border Circle(double size) =>
        new() { Style = Res("EqSkeletonBlockStyle"), Width = size, Height = size, CornerRadius = new CornerRadius(size / 2) };

    private static Border GlassCard(UIElement child, Thickness padding) =>
        new() { Style = Res("EqCardStyle"), Padding = padding, Child = child };

    /// <summary>Page title and subtitle on the left, the primary action on the right.</summary>
    public static Grid Header(double actionWidth)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Block(180, 24));
        titles.Children.Add(Block(300));
        grid.Children.Add(titles);
        var action = Pill(actionWidth);
        Grid.SetColumn(action, 1);
        grid.Children.Add(action);
        return grid;
    }

    /// <summary>One card per KPI: icon, divider, label and value, sharing the row like the real <see cref="KpiRow"/>.</summary>
    public static KpiRow Kpis(int count)
    {
        var row = new KpiRow();
        for (var i = 0; i < count; i++)
        {
            var content = new Grid { ColumnSpacing = 12 };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = Circle(28);
            icon.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(icon);
            var text = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Block(88));
            text.Children.Add(Block(124, 22));
            Grid.SetColumn(text, 1);
            content.Children.Add(text);
            row.Children.Add(new Border { Style = Res("EqCardStyle"), Padding = new Thickness(16, 14, 16, 14), Child = content });
        }

        return row;
    }

    /// <summary>The filter toolbar card: a few filter buttons and the search field.</summary>
    public static Border FilterBar()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var width in new double[] { 112, 150, 150, 130 })
        {
            filters.Children.Add(Pill(width));
        }

        grid.Children.Add(filters);
        var search = Pill(280);
        Grid.SetColumn(search, 2);
        grid.Children.Add(search);
        return GlassCard(grid, new Thickness(12, 10, 12, 10));
    }

    /// <summary>A table card edge to edge: header band, banded rows that fill the height they are given, and the footer bar.</summary>
    public static Border Table(int columns, double rowHeight)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid { Style = Res("EqTableHeaderStyle"), Padding = new Thickness(20, 0, 20, 0), CornerRadius = new CornerRadius(12, 12, 0, 0) };
        AddColumns(header, columns);
        for (var column = 0; column < columns; column++)
        {
            AddCell(header, column, Block(CellWidths[column % CellWidths.Length] * 0.7));
        }

        grid.Children.Add(header);

        var body = new Grid();
        Grid.SetRow(body, 1);
        body.SizeChanged += (_, e) =>
        {
            body.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            FillRows(body, columns, rowHeight, e.NewSize.Height);
        };
        grid.Children.Add(body);

        var footer = new Grid { Style = Res("EqTableFooterStyle") };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(Block(150));
        var export = Pill(96, 32);
        Grid.SetColumn(export, 1);
        footer.Children.Add(export);
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);

        return GlassCard(grid, new Thickness(0));
    }

    private static void FillRows(Grid body, int columns, double rowHeight, double height)
    {
        body.Children.Clear();
        var rows = new StackPanel();
        var count = (int)Math.Ceiling(height / rowHeight);
        for (var index = 0; index < count; index++)
        {
            var row = new Grid { Style = Res("EqTableRowStyle"), Height = rowHeight, Padding = new Thickness(20, 0, 20, 0) };
            if (index % 2 == 1)
            {
                // The band covers the whole row, under every column.
                var band = new Border { Style = Res("EqTableBandStyle"), Margin = new Thickness(-20, 0, -20, 0) };
                Grid.SetColumnSpan(band, columns);
                row.Children.Add(band);
            }

            AddColumns(row, columns);
            for (var column = 0; column < columns; column++)
            {
                AddCell(row, column, Block(CellWidths[(column + index) % CellWidths.Length]));
            }

            rows.Children.Add(row);
        }

        body.Children.Add(rows);
    }

    private static void AddColumns(Grid grid, int columns)
    {
        grid.ColumnSpacing = 8;
        for (var column = 0; column < columns; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
    }

    private static void AddCell(Grid grid, int column, UIElement cell)
    {
        Grid.SetColumn((FrameworkElement)cell, column);
        grid.Children.Add(cell);
    }

    /// <summary>Header, KPI cards, filter bar and table: Inventory, Sales and Movements.</summary>
    public static Grid ListPage(int kpiCount, int columns)
    {
        var page = Rows(16, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star));
        Place(page, Header(150), 0);
        Place(page, Kpis(kpiCount), 1);
        Place(page, FilterBar(), 2);
        Place(page, Table(columns, 56), 3);
        return page;
    }

    /// <summary>Title and date button, KPI cards, the sales trend and top brands cards, and the stock by type card.</summary>
    public static Grid DashboardPage(int kpiCount)
    {
        var page = Rows(16, GridLength.Auto, GridLength.Auto, new GridLength(1.3, GridUnitType.Star), new GridLength(1, GridUnitType.Star));

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Block(200, 26);
        header.Children.Add(title);
        var date = Pill(226);
        Grid.SetColumn(date, 1);
        header.Children.Add(date);
        Place(page, header, 0);
        Place(page, Kpis(kpiCount), 1);

        var charts = new Grid { ColumnSpacing = 16 };
        charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 360 });
        charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        charts.Children.Add(GlassCard(TrendCard(), new Thickness(24)));
        var brands = GlassCard(BrandsCard(), new Thickness(24));
        Grid.SetColumn(brands, 1);
        charts.Children.Add(brands);
        Place(page, charts, 2);

        Place(page, GlassCard(TypesCard(), new Thickness(24)), 3);
        return page;
    }

    private static Grid TrendCard()
    {
        var card = Rows(12, GridLength.Auto, new GridLength(1, GridUnitType.Star));
        var top = new Grid { Height = 36 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(Block(150, 16));
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        // The range chips are true pills, like the real ones.
        for (var i = 0; i < 2; i++)
        {
            var chip = Pill(76);
            chip.CornerRadius = new CornerRadius(18);
            chips.Children.Add(chip);
        }
        Grid.SetColumn(chips, 1);
        top.Children.Add(chips);
        Place(card, top, 0);

        // Bars of different heights stand in for the trend: each column splits its height in star parts, so they scale with the card.
        var bars = new Grid { ColumnSpacing = 10 };
        double[] shares = [35, 55, 45, 70, 50, 85, 60, 75, 45, 65, 90, 55];
        for (var i = 0; i < shares.Length; i++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var column = new Grid();
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100 - shares[i], GridUnitType.Star) });
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(shares[i], GridUnitType.Star) });
            var bar = Bar(0);
            bar.Height = double.NaN;
            bar.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetRow(bar, 1);
            column.Children.Add(bar);
            Grid.SetColumn(column, i);
            bars.Children.Add(column);
        }

        Place(card, bars, 1);
        return card;
    }

    private static Grid BrandsCard()
    {
        var card = Rows(12, GridLength.Auto, new GridLength(1, GridUnitType.Star));
        var title = Block(130, 16);
        title.Margin = new Thickness(0, 10, 0, 10);
        Place(card, title, 0);
        var list = new Grid();
        for (var i = 0; i < 5; i++)
        {
            list.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var row = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
            row.Children.Add(Block(90 + (i % 3) * 24));
            row.Children.Add(Bar(6));
            Grid.SetRow(row, i);
            list.Children.Add(row);
        }

        Place(card, list, 1);
        return card;
    }

    private static Grid TypesCard()
    {
        var card = Rows(16, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star));
        var title = Block(150, 16);
        title.Margin = new Thickness(0, 10, 0, 10);
        Place(card, title, 0);
        Place(card, Bar(44), 1);
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 28, VerticalAlignment = VerticalAlignment.Top };
        for (var i = 0; i < 6; i++)
        {
            var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            entry.Children.Add(Circle(12));
            entry.Children.Add(Block(70 + (i % 3) * 16));
            legend.Children.Add(entry);
        }

        Place(card, legend, 2);
        return card;
    }

    /// <summary>The whole signed-in window before its first screen: sidebar, top bar and the Dashboard skeleton in the content area.</summary>
    public static Grid Shell(double sidebarWidth, int dashboardKpis)
    {
        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var expanded = sidebarWidth > 120;
        var panel = Rows(4, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        var logo = Block(expanded ? 110 : 28, 24);
        logo.Margin = new Thickness(8, 6, 8, 22);
        logo.HorizontalAlignment = expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Place(panel, logo, 0);
        var nav = new StackPanel { Spacing = 4 };
        for (var i = 0; i < 4; i++)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Height = 40, Padding = new Thickness(expanded ? 12 : 0, 0, 0, 0) };
            item.HorizontalAlignment = expanded ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
            item.Children.Add(Circle(24));
            if (expanded)
            {
                item.Children.Add(Block(70 + (i % 2) * 20));
            }

            nav.Children.Add(item);
        }

        Place(panel, nav, 1);
        var account = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(8), HorizontalAlignment = expanded ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
        account.Children.Add(Circle(32));
        if (expanded)
        {
            var who = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            who.Children.Add(Block(96));
            who.Children.Add(Block(56, 10));
            account.Children.Add(who);
        }

        Place(panel, account, 3);
        var sidebar = new Border
        {
            Style = Res("EqCardStyle"),
            Width = sidebarWidth,
            Padding = new Thickness(expanded ? 12 : 8, 16, expanded ? 12 : 8, 16),
            CornerRadius = (CornerRadius)Application.Current.Resources["EqRadiusXl"],
            Margin = new Thickness(24, 32, 0, 24),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = panel,
        };
        shell.Children.Add(sidebar);

        var column = new Grid { Margin = new Thickness(12, 0, 24, 0) };
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(column, 1);

        var bar = new Grid { ColumnSpacing = 12 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var search = Pill(360);
        search.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(search);
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 6; i++)
        {
            icons.Children.Add(Circle(i < 4 ? 36 : 28));
        }

        Grid.SetColumn(icons, 1);
        bar.Children.Add(icons);
        var topBar = new Border
        {
            Style = Res("EqCardStyle"),
            Padding = new Thickness(16, 0, 16, 0),
            CornerRadius = (CornerRadius)Application.Current.Resources["EqRadiusLg"],
            Child = bar,
        };
        Grid.SetRow(topBar, 1);
        column.Children.Add(topBar);

        var content = DashboardPage(dashboardKpis);
        content.Margin = new Thickness(0, 24, 0, 24);
        Grid.SetRow(content, 2);
        column.Children.Add(content);
        shell.Children.Add(column);
        return shell;
    }

    private static Grid Rows(double spacing, params GridLength[] heights)
    {
        var grid = new Grid { RowSpacing = spacing };
        foreach (var height in heights)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
        }

        return grid;
    }

    private static void Place(Grid grid, UIElement child, int row)
    {
        Grid.SetRow((FrameworkElement)child, row);
        grid.Children.Add(child);
    }
}
