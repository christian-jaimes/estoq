using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Estoq.App.Controls;

/// <summary>
/// One segment of a <see cref="StackedBar"/>: its share of the bar (0 to 1), its chart colour slot, the two lines of its hover card
/// (the name, then the figures) and the short label written inside it (the percentage).
/// </summary>
public sealed record StackedSegment(double Fraction, int ColorIndex, string Title, string Detail, string Label);

/// <summary>
/// A single rounded bar cut into segments whose widths follow their fractions, with a small gap between them. Each segment shows its label when it is
/// wide enough. Hovering a segment dims the others and shows a card below it (the same look as the <see cref="AreaChart"/> tooltip).
/// Used for the store product types.
/// </summary>
public sealed partial class StackedBar : Grid
{
    public static readonly DependencyProperty SegmentsProperty =
        DependencyProperty.Register(nameof(Segments), typeof(IReadOnlyList<StackedSegment>), typeof(StackedBar), new PropertyMetadata(null, (d, _) => ((StackedBar)d).Draw()));

    private const double BarHeight = 44;
    private const double Gap = 2;
    private const double BarRadius = 10;
    private const double TipGap = 8;
    private const double MinLabelWidth = 32;
    private const double PopScaleX = 1.03;
    private const double PopScaleY = 1.12;
    private const int PopMilliseconds = 100;

    private readonly Grid _track = new() { Height = BarHeight };
    private readonly Canvas _hover = new() { IsHitTestVisible = false };
    private readonly Border _tip = new() { Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
    private readonly TextBlock _tipTitle = new() { FontSize = 12 };
    private readonly TextBlock _tipDetail = new() { FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly List<(double Left, double Width, Border Piece)> _pieces = [];
    private int _hovered = -1;

    public StackedBar()
    {
        Height = BarHeight;
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var lines = new StackPanel { Spacing = 2 };
        lines.Children.Add(_tipTitle);
        lines.Children.Add(_tipDetail);
        _tip.Child = lines;
        _hover.Children.Add(_tip);
        Children.Add(_track);
        Children.Add(_hover);
        SizeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
        ActualThemeChanged += (_, _) => Draw();
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) => HideHover();
    }

    public IReadOnlyList<StackedSegment>? Segments
    {
        get => (IReadOnlyList<StackedSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    private void Draw()
    {
        HideHover();
        _track.Children.Clear();
        _pieces.Clear();
        _tip.Background = Services.ThemeBrushes.Get(this, "EqSurfaceElevatedBrush");
        _tip.BorderBrush = Services.ThemeBrushes.Get(this, "EqBorderBrush");
        _tipTitle.Foreground = Services.ThemeBrushes.Get(this, "EqTextSecondaryBrush");
        _tipDetail.Foreground = Services.ThemeBrushes.Get(this, "EqTextBrush");
        if (Segments is not { Count: > 0 } segments || ActualWidth <= 0)
        {
            return;
        }

        var usable = Math.Max(0, ActualWidth - Gap * (segments.Count - 1));
        var left = 0d;
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            var width = Math.Max(0, segment.Fraction) * usable;
            var piece = new Border
            {
                Width = width,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(left, 0, 0, 0),
                // Square segments; only the ends of the whole bar are rounded.
                CornerRadius = new CornerRadius(index == 0 ? BarRadius : 0, index == segments.Count - 1 ? BarRadius : 0, index == segments.Count - 1 ? BarRadius : 0, index == 0 ? BarRadius : 0),
                Background = ChartPalette.Brush(this, segment.ColorIndex),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new CompositeTransform(),
            };
            if (width >= MinLabelWidth)
            {
                piece.Child = new TextBlock
                {
                    Text = segment.Label,
                    FontSize = 14,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = LabelBrush(segment.ColorIndex),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap,
                };
            }

            _track.Children.Add(piece);
            _pieces.Add((left, width, piece));
            left += width + Gap;
        }
    }

    /// <summary>The label colour with the better contrast on this segment: the theme's dark or its light text colour, whichever reads more clearly.</summary>
    private Microsoft.UI.Xaml.Media.Brush LabelBrush(int colorIndex)
    {
        var dark = ActualTheme == ElementTheme.Light ? "EqTextBrush" : "EqBgBrush";
        var light = ActualTheme == ElementTheme.Light ? "EqBgBrush" : "EqTextBrush";
        var darkBrush = Services.ThemeBrushes.Get(this, dark);
        var lightBrush = Services.ThemeBrushes.Get(this, light);
        if (ChartPalette.Brush(this, colorIndex) is not Microsoft.UI.Xaml.Media.SolidColorBrush fill
            || darkBrush is not Microsoft.UI.Xaml.Media.SolidColorBrush darkText
            || lightBrush is not Microsoft.UI.Xaml.Media.SolidColorBrush lightText)
        {
            return lightBrush;
        }

        var background = Luminance(fill.Color);
        return Contrast(background, Luminance(darkText.Color)) >= Contrast(background, Luminance(lightText.Color)) ? darkBrush : lightBrush;
    }

    private static double Luminance(Windows.UI.Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (Segments is not { } segments || _pieces.Count == 0)
        {
            return;
        }

        var point = e.GetCurrentPoint(_track).Position;
        if (point.Y < 0 || point.Y > BarHeight || point.X < 0)
        {
            HideHover();
            return;
        }

        // The segment whose span (up to the start of the next one, so the gaps belong to a segment) holds the pointer.
        var hit = -1;
        for (var i = 0; i < _pieces.Count; i++)
        {
            var end = i + 1 < _pieces.Count ? _pieces[i + 1].Left : ActualWidth;
            if (point.X >= _pieces[i].Left && point.X < end)
            {
                hit = i;
                break;
            }
        }

        if (hit < 0)
        {
            HideHover();
            return;
        }

        for (var i = 0; i < _pieces.Count; i++)
        {
            _pieces[i].Piece.Opacity = i == hit ? 1 : 0.55;
        }

        // The segment under the pointer pops (a little taller and wider, around its centre, over its neighbours); the one left shrinks back.
        if (hit != _hovered)
        {
            Pop(_hovered, false);
            Pop(hit, true);
            _hovered = hit;
        }

        _tipTitle.Text = segments[hit].Title;
        _tipDetail.Text = segments[hit].Detail;
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var centre = _pieces[hit].Left + _pieces[hit].Width / 2;
        Canvas.SetLeft(_tip, Math.Clamp(centre - _tip.DesiredSize.Width / 2, 0, Math.Max(0, ActualWidth - _tip.DesiredSize.Width)));
        // The bar sits at the top of its card, so the card opens below it, over the legend.
        Canvas.SetTop(_tip, BarHeight + TipGap);
        _tip.Visibility = Visibility.Visible;
    }

    /// <summary>Grows a segment to its popped size (ease-out) or back to rest (ease-in-out) in 100 ms; at once when the system turns animations off.</summary>
    private void Pop(int index, bool grow)
    {
        if (index < 0 || index >= _pieces.Count || _pieces[index].Piece.RenderTransform is not CompositeTransform transform)
        {
            return;
        }

        var piece = _pieces[index].Piece;
        Canvas.SetZIndex(piece, grow ? 1 : 0);
        var scaleX = grow ? PopScaleX : 1;
        var scaleY = grow ? PopScaleY : 1;
        if (!new UISettings().AnimationsEnabled)
        {
            transform.ScaleX = scaleX;
            transform.ScaleY = scaleY;
            return;
        }

        EasingFunctionBase easing = new QuadraticEase { EasingMode = grow ? EasingMode.EaseOut : EasingMode.EaseInOut };
        var storyboard = new Storyboard();
        foreach (var (property, to) in new[] { (nameof(CompositeTransform.ScaleX), scaleX), (nameof(CompositeTransform.ScaleY), scaleY) })
        {
            var animation = new DoubleAnimation { To = to, Duration = TimeSpan.FromMilliseconds(PopMilliseconds), EasingFunction = easing };
            Storyboard.SetTarget(animation, transform);
            Storyboard.SetTargetProperty(animation, property);
            storyboard.Children.Add(animation);
        }

        storyboard.Begin();
    }

    private void HideHover()
    {
        Pop(_hovered, false);
        _hovered = -1;
        _tip.Visibility = Visibility.Collapsed;
        foreach (var (_, _, piece) in _pieces)
        {
            piece.Opacity = 1;
        }
    }
}
