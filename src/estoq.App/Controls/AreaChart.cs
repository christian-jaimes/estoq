using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Foundation;

namespace Estoq.App.Controls;

/// <summary>One point of an <see cref="AreaChart"/>: the text under the axis, the value, and the two lines of its tooltip (the date or range, then the amount).</summary>
public sealed record ChartPoint(string Label, decimal Value, string TooltipTitle, string TooltipDetail);

/// <summary>
/// A gold area chart with value gridlines, labels under the axis and a hover marker with the exact value.
/// <see cref="AxisFormat"/> writes the value-axis labels (compact amounts).
/// </summary>
public sealed partial class AreaChart : Grid
{
    public static readonly DependencyProperty PointsProperty =
        DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<ChartPoint>), typeof(AreaChart), new PropertyMetadata(null, (d, _) => ((AreaChart)d).OnPointsChanged()));

    public static readonly DependencyProperty SelectedIndexProperty =
        DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(AreaChart), new PropertyMetadata(-1, (d, _) => ((AreaChart)d).OnSelectionChanged()));

    private const double LeftGutter = 56;
    private const double BottomGutter = 28;
    private const double TopGutter = 12;
    private const double RightGutter = 12;
    private const int GridLines = 4;
    private const double PopScale = 1.5;
    private const double SelectedPopScale = 2.1;
    private const double MarkerClearance = 20;

    private readonly Canvas _canvas = new();
    private readonly Canvas _ghost = new() { IsHitTestVisible = false };
    private readonly Tween _tween = new();
    private readonly List<(UIElement Element, double Opacity)> _selectionVisuals = [];
    private List<double> _shown = [];
    private double _shownMax;
    private bool _hasDrawn;
    private readonly Canvas _hover = new() { IsHitTestVisible = false };
    private readonly Border _tip = new() { Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
    private readonly TextBlock _tipTitle = new() { FontSize = 12 };
    private readonly TextBlock _tipDetail = new() { FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    // The hover marker: a dot with a soft halo that pops when the pointer is near a point. Two of them, so that when the pointer moves to another point the
    // old one shrinks away while the new one pops.
    private readonly Marker[] _markers = [new(), new()];
    private int _activeMarker;
    private int _hoverIndex = -1;
    private readonly Line _guide = new() { StrokeThickness = 1, Visibility = Visibility.Collapsed };
    private List<Point> _positions = [];

    public AreaChart()
    {
        Background = new SolidColorBrush(Colors.Transparent);
        Children.Add(_ghost);
        Children.Add(_canvas);
        Children.Add(_hover);
        var tipLines = new StackPanel { Spacing = 2 };
        tipLines.Children.Add(_tipTitle);
        tipLines.Children.Add(_tipDetail);
        _tip.Child = tipLines;
        _hover.Children.Add(_guide);
        _hover.Children.Add(_markers[0].Root);
        _hover.Children.Add(_markers[1].Root);
        _hover.Children.Add(_tip);
        SizeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
        ActualThemeChanged += (_, _) => Draw();
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) =>
        {
            HideHover();
            ProtectedCursor = null;
        };
        Tapped += OnTapped;
    }

    /// <summary>Raised with the index of the point (the bucket) nearest to a click or tap in the plot.</summary>
    public event EventHandler<int>? PointInvoked;

    /// <summary>The index of the selected point (marked with a filled dot and a vertical guide), or -1 for none.</summary>
    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public IReadOnlyList<ChartPoint>? Points
    {
        get => (IReadOnlyList<ChartPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    /// <summary>Writes a value-axis label, for example "$1.2K". Without it the plain number is shown.</summary>
    public Func<decimal, string>? AxisFormat { get; set; }

    /// <summary>Draws the chart as it is now (a resize, a theme change, a selection): every value at its final place, at once.</summary>
    private void Draw()
    {
        _tween.Stop();
        EndCrossFade();
        HideHover();
        if (Points is { Count: >= 2 } points)
        {
            Render(Values(points), Ceiling(points));
        }
        else
        {
            Render([], 0);
        }
    }

    private static List<double> Values(IReadOnlyList<ChartPoint> points) => [.. points.Select(point => (double)point.Value)];

    private static double Ceiling(IReadOnlyList<ChartPoint> points) => (double)NiceCeiling(points.Max(point => point.Value));

    /// <summary>
    /// New points: with the same number of points on the same axis the line and area morph from the values shown to the new ones (the shown values are where
    /// a running morph stands, so a new change restarts from there); when the number of points or the axis scale changes, the old drawing cross-fades into the
    /// new one instead. A data tween (<see cref="Motion.DataMilliseconds"/> ms); the first drawing, a resize and "animations off" apply at once. Hover and click
    /// use the geometry drawn at that moment (it reaches the final one within the tween).
    /// </summary>
    private void OnPointsChanged()
    {
        if (Points is not { Count: >= 2 } points || ActualWidth <= 0 || !_hasDrawn || !Motion.Enabled)
        {
            Draw();
            return;
        }

        var target = Values(points);
        var targetMax = Ceiling(points);
        _tween.Stop();
        EndCrossFade();
        HideHover();
        if (_shown.Count == target.Count && Math.Abs(_shownMax - targetMax) < 1e-9)
        {
            var from = _shown.ToArray();
            _tween.Start(t => Render(t >= 1 ? target : [.. target.Select((value, i) => from[i] + (value - from[i]) * t)], targetMax));
            return;
        }

        // Another shape or scale: the old drawing moves to a layer behind and fades out while the new one fades in.
        foreach (var child in _canvas.Children.ToList())
        {
            _canvas.Children.Remove(child);
            _ghost.Children.Add(child);
        }

        Render(target, targetMax);
        _canvas.Opacity = 0;
        _ghost.Opacity = 1;
        _tween.Start(t =>
        {
            _canvas.Opacity = t;
            _ghost.Opacity = 1 - t;
            if (t >= 1)
            {
                EndCrossFade();
            }
        });
    }

    private void EndCrossFade()
    {
        _ghost.Children.Clear();
        _ghost.Opacity = 1;
        _canvas.Opacity = 1;
    }

    /// <summary>A new selection: the guide line and the marker fade in (100 ms) instead of appearing.</summary>
    private void OnSelectionChanged()
    {
        Draw();
        if (!Motion.Enabled)
        {
            return;
        }

        foreach (var (element, opacity) in _selectionVisuals)
        {
            element.Opacity = 0;
            PopMotion.Fade(element, opacity, true);
        }
    }

    private void Render(IReadOnlyList<double> values, double max)
    {
        _canvas.Children.Clear();
        _positions = [];
        _selectionVisuals.Clear();
        var points = Points;
        var plotWidth = ActualWidth - LeftGutter - RightGutter;
        var plotHeight = ActualHeight - TopGutter - BottomGutter;
        if (points is null || points.Count < 2 || values.Count != points.Count || plotWidth <= 0 || plotHeight <= 0)
        {
            _hasDrawn = false;
            return;
        }

        var secondary = Services.ThemeBrushes.Get(this, "EqTextSecondaryBrush");
        var border = Services.ThemeBrushes.Get(this, "EqBorderBrush");
        var gold = Services.ThemeBrushes.Get(this, "EqGoldBrush");

        // A round top value (the caller's) so the gridlines land on tidy numbers.
        for (var i = 0; i <= GridLines; i++)
        {
            var y = TopGutter + plotHeight - plotHeight * i / GridLines;
            _canvas.Children.Add(new Line { X1 = LeftGutter, X2 = LeftGutter + plotWidth, Y1 = y, Y2 = y, Stroke = border, StrokeThickness = 1, Opacity = i == 0 ? 1 : 0.6 });
            var value = (decimal)(max * i / GridLines);
            var label = new TextBlock { Text = AxisFormat?.Invoke(value) ?? value.ToString("0"), FontSize = 12, Foreground = secondary, TextAlignment = Microsoft.UI.Xaml.TextAlignment.Right, Width = LeftGutter - 10 };
            Canvas.SetLeft(label, 0);
            Canvas.SetTop(label, y - 9);
            _canvas.Children.Add(label);
        }

        for (var i = 0; i < points.Count; i++)
        {
            var x = LeftGutter + plotWidth * i / (points.Count - 1);
            var y = TopGutter + plotHeight - (max == 0 ? 0 : values[i] / max) * plotHeight;
            _positions.Add(new Point(x, y));
        }

        var linePoints = new PointCollection();
        var area = new PathFigure { StartPoint = new Point(_positions[0].X, TopGutter + plotHeight), IsClosed = true };
        foreach (var position in _positions)
        {
            area.Segments.Add(new LineSegment { Point = position });
            linePoints.Add(position);
        }

        area.Segments.Add(new LineSegment { Point = new Point(_positions[^1].X, TopGutter + plotHeight) });
        var areaGeometry = new PathGeometry();
        areaGeometry.Figures.Add(area);
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        var goldColor = ((SolidColorBrush)gold).Color;
        fill.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(110, goldColor.R, goldColor.G, goldColor.B), Offset = 0 });
        fill.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, goldColor.R, goldColor.G, goldColor.B), Offset = 1 });
        _canvas.Children.Add(new Path { Data = areaGeometry, Fill = fill });
        _canvas.Children.Add(new Polyline { Points = linePoints, Stroke = gold, StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round });

        // The selected point: a guide line down to the axis and a filled marker, kept while the others are only shown on hover.
        if (SelectedIndex >= 0 && SelectedIndex < _positions.Count)
        {
            var chosen = _positions[SelectedIndex];
            var guide = new Line { X1 = chosen.X, X2 = chosen.X, Y1 = TopGutter, Y2 = TopGutter + plotHeight, Stroke = gold, StrokeThickness = 1.5, Opacity = 0.6 };
            _canvas.Children.Add(guide);
            _selectionVisuals.Add((guide, 0.6));
            var marker = new Ellipse { Width = 14, Height = 14, Fill = gold, Stroke = Services.ThemeBrushes.Get(this, "EqSurfaceBrush"), StrokeThickness = 2 };
            Canvas.SetLeft(marker, chosen.X - 7);
            Canvas.SetTop(marker, chosen.Y - 7);
            _canvas.Children.Add(marker);
            _selectionVisuals.Add((marker, 1));
        }

        // About seven labels under the axis, whatever the number of points.
        var step = Math.Max(1, (int)Math.Ceiling(points.Count / 7d));
        for (var i = 0; i < points.Count; i += step)
        {
            var label = new TextBlock { Text = points[i].Label, FontSize = 12, Foreground = secondary, TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center, Width = 64 };
            Canvas.SetLeft(label, _positions[i].X - 32);
            Canvas.SetTop(label, TopGutter + plotHeight + 8);
            _canvas.Children.Add(label);
        }

        foreach (var marker in _markers)
        {
            marker.Halo.Fill = gold;
            marker.Dot.Fill = gold;
            marker.Dot.Stroke = Services.ThemeBrushes.Get(this, "EqSurfaceBrush");
        }

        _guide.Stroke = border;
        _guide.Y1 = TopGutter;
        _guide.Y2 = TopGutter + plotHeight;
        _tip.Background = Services.ThemeBrushes.Get(this, "EqSurfaceElevatedBrush");
        _tip.BorderBrush = border;
        _tipTitle.Foreground = secondary;
        _tipDetail.Foreground = Services.ThemeBrushes.Get(this, "EqTextBrush");

        _shown = [.. values];
        _shownMax = max;
        _hasDrawn = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_positions.Count < 2 || Points is not { } points)
        {
            return;
        }

        var nearest = NearestIndex(e.GetCurrentPoint(this).Position.X);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);

        var position = _positions[nearest];
        _guide.X1 = _guide.X2 = position.X;
        if (nearest != _hoverIndex)
        {
            PopMarker(nearest, position);
        }

        _tipTitle.Text = points[nearest].TooltipTitle;
        _tipDetail.Text = points[nearest].TooltipDetail;
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var left = Math.Clamp(position.X - _tip.DesiredSize.Width / 2, 0, Math.Max(0, ActualWidth - _tip.DesiredSize.Width));
        Canvas.SetLeft(_tip, left);
        // Centred above the point, clear of its popped marker; below it when there is no room above, so the marker is never covered.
        var above = position.Y - _tip.DesiredSize.Height - MarkerClearance;
        Canvas.SetTop(_tip, above >= 0 ? above : Math.Min(position.Y + MarkerClearance, Math.Max(0, ActualHeight - _tip.DesiredSize.Height)));
        _guide.Visibility = _tip.Visibility = Visibility.Visible;
    }

    /// <summary>The point whose x is closest to <paramref name="x"/>: a click anywhere in the plot picks the bucket under it, no need to hit the dot.</summary>
    private int NearestIndex(double x)
    {
        var nearest = 0;
        for (var i = 1; i < _positions.Count; i++)
        {
            if (Math.Abs(_positions[i].X - x) < Math.Abs(_positions[nearest].X - x))
            {
                nearest = i;
            }
        }

        return nearest;
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        var position = e.GetPosition(this);
        if (_positions.Count >= 2 && position.X >= LeftGutter - 8 && position.Y <= ActualHeight - BottomGutter + 8)
        {
            PointInvoked?.Invoke(this, NearestIndex(position.X));
        }

        // A tap in the chart is never a tap on "empty space" (which clears the filters).
        e.Handled = true;
    }

    /// <summary>
    /// Pops the marker of a point: the previous one (if any) shrinks back and fades out while a free one appears at the new point and grows, with its halo.
    /// The selected point pops further, so it stays distinct from the filled dot it already has.
    /// </summary>
    private void PopMarker(int index, Point position)
    {
        if (_hoverIndex >= 0)
        {
            _markers[_activeMarker].Rest();
        }

        _activeMarker = 1 - _activeMarker;
        var marker = _markers[_activeMarker];
        marker.PlaceAt(position);
        marker.Grow(index == SelectedIndex ? SelectedPopScale : PopScale);
        _hoverIndex = index;
    }

    private void HideHover()
    {
        if (_hoverIndex >= 0)
        {
            _markers[_activeMarker].Rest();
            _hoverIndex = -1;
        }

        _guide.Visibility = _tip.Visibility = Visibility.Collapsed;
    }

    /// <summary>A hover marker: a small dot (radius 4) over a soft halo, scaled as a whole by a render transform, so nothing around it moves.</summary>
    private sealed class Marker
    {
        private const double Box = 24;

        public Marker()
        {
            Halo = new Ellipse { Width = 18, Height = 18, Opacity = 0.25, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Dot = new Ellipse { Width = 8, Height = 8, StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Transform = new CompositeTransform();
            Root = new Grid { Width = Box, Height = Box, IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = Transform };
            Root.Children.Add(Halo);
            Root.Children.Add(Dot);
        }

        public Grid Root { get; }

        public Ellipse Halo { get; }

        public Ellipse Dot { get; }

        private CompositeTransform Transform { get; }

        public void PlaceAt(Point position)
        {
            Canvas.SetLeft(Root, position.X - Box / 2);
            Canvas.SetTop(Root, position.Y - Box / 2);
            PopMotion.Scale(Transform, 1, 1, false, animate: false);
            Root.Opacity = 0;
        }

        public void Grow(double scale)
        {
            PopMotion.Scale(Transform, scale, scale, true);
            PopMotion.Fade(Root, 1, true);
        }

        public void Rest()
        {
            PopMotion.Scale(Transform, 1, 1, false);
            PopMotion.Fade(Root, 0, false);
        }
    }

    /// <summary>The next "round" number at or above the value: 1, 2, 2.5 or 5 times a power of ten. At least 4, so an empty chart still has an axis.</summary>
    internal static decimal NiceCeiling(decimal value)
    {
        if (value <= 4m)
        {
            return 4m;
        }

        var magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)value)));
        foreach (var factor in new[] { 1m, 2m, 2.5m, 5m, 10m })
        {
            if (value <= factor * magnitude)
            {
                return factor * magnitude;
            }
        }

        return 10m * magnitude;
    }
}
