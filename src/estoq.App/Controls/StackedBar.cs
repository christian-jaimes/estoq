using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Estoq.App.Controls;

/// <summary>
/// One segment of a <see cref="StackedBar"/>: its share of the bar (0 to 1), its chart colour slot, what its hover card shows (the name, then the sales amount,
/// the quantity and the share, already formatted), the short label written inside it (the percentage) and its <paramref name="Key"/>, which identifies it when
/// it is clicked or selected.
/// </summary>
public sealed record StackedSegment(double Fraction, int ColorIndex, string Title, string Sales, string Quantity, string Share, string Label, string Key);

/// <summary>
/// A single bar cut into square segments whose widths follow their fractions, with only the ends of the whole bar rounded and a small gap between segments.
/// A segment shows its label when it is wide enough. Hovering a segment pops it, dims the others and shows a card below the bar (the look of the
/// <see cref="AreaChart"/> tooltip). A click raises <see cref="SegmentInvoked"/>; the segment whose key is <see cref="SelectedKey"/> stays popped and the
/// others stay dimmed. Used for the store product types.
/// </summary>
public sealed partial class StackedBar : Grid
{
    public static readonly DependencyProperty SegmentsProperty =
        DependencyProperty.Register(nameof(Segments), typeof(IReadOnlyList<StackedSegment>), typeof(StackedBar), new PropertyMetadata(null, (d, _) => ((StackedBar)d).OnSegmentsChanged()));

    public static readonly DependencyProperty SelectedKeyProperty =
        DependencyProperty.Register(nameof(SelectedKey), typeof(string), typeof(StackedBar), new PropertyMetadata(null, (d, _) => ((StackedBar)d).UpdateSelection()));

    private const double BarHeight = 44;
    private const double Gap = 2;
    private const double BarRadius = 10;
    private const double TipGap = 8;
    private const double MinLabelWidth = 32;
    private const double PopScaleX = 1.03;
    private const double PopScaleY = 1.12;

    private readonly Grid _track = new() { Height = BarHeight };
    private readonly Canvas _hover = new() { IsHitTestVisible = false };
    private readonly Border _tip = new() { Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
    private readonly Ellipse _tipDot = new() { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _tipTitle = new() { FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock[] _tipLabels = [new() { FontSize = 12 }, new() { FontSize = 12 }, new() { FontSize = 12 }];
    private readonly TextBlock[] _tipValues =
    [
        new() { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right },
        new() { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right },
        new() { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right },
    ];
    private readonly List<(double Left, double Width, Border Piece)> _pieces = [];
    private List<bool> _popped = [];
    private List<string> _keys = [];
    private readonly Tween _tween = new();
    private int _hovered = -1;
    private int _selected = -1;

    public StackedBar()
    {
        Height = BarHeight;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        // The hover card: the colour dot and the name, then the sales, the quantity and the share, each as a muted label on the left and the value on the right.
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(_tipDot);
        header.Children.Add(_tipTitle);
        var figures = new Grid { ColumnSpacing = 16, RowSpacing = 2 };
        figures.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        figures.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < _tipLabels.Length; i++)
        {
            figures.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_tipLabels[i], i);
            Grid.SetRow(_tipValues[i], i);
            Grid.SetColumn(_tipValues[i], 1);
            figures.Children.Add(_tipLabels[i]);
            figures.Children.Add(_tipValues[i]);
        }

        var lines = new StackPanel { Spacing = 6 };
        lines.Children.Add(header);
        lines.Children.Add(figures);
        _tip.Child = lines;
        _hover.Children.Add(_tip);
        Children.Add(_track);
        Children.Add(_hover);
        SizeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
        ActualThemeChanged += (_, _) => Draw();
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) => HideHover();
        Tapped += OnTapped;
    }

    /// <summary>The captions of the hover card's rows (localized by the page).</summary>
    public string SalesCaption { get; set; } = string.Empty;

    public string QuantityCaption { get; set; } = string.Empty;

    public string ShareCaption { get; set; } = string.Empty;

    /// <summary>Raised when a segment is clicked or tapped.</summary>
    public event EventHandler<StackedSegment>? SegmentInvoked;

    public IReadOnlyList<StackedSegment>? Segments
    {
        get => (IReadOnlyList<StackedSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>The key of the selected segment (it stays popped, the others dimmed), or null for none.</summary>
    public string? SelectedKey
    {
        get => (string?)GetValue(SelectedKeyProperty);
        set => SetValue(SelectedKeyProperty, value);
    }

    /// <summary>Draws the bar as it is now (a resize, a theme change): every segment at its final place, at once.</summary>
    private void Draw() => Rebuild(animate: false);

    /// <summary>
    /// New segments: they are matched with the ones shown by key, and each glides from the position and width it has on screen to its new ones (a data
    /// tween of <see cref="Motion.DataMilliseconds"/> ms, restarted from where a running one stands); a new key grows from nothing at its place and a key that
    /// is gone just drops out. Colours and labels change at once. Hover and click use the geometry of that moment, which reaches the final one within the tween.
    /// </summary>
    private void OnSegmentsChanged() => Rebuild(animate: _pieces.Count > 0 && ActualWidth > 0 && Motion.Enabled);

    private void Rebuild(bool animate)
    {
        var before = new Dictionary<string, (double Left, double Width)>(StringComparer.OrdinalIgnoreCase);
        if (animate)
        {
            for (var i = 0; i < _pieces.Count && i < _keys.Count; i++)
            {
                before[_keys[i]] = (_pieces[i].Left, _pieces[i].Width);
            }
        }

        _tween.Stop();
        _hovered = -1;
        _tip.Visibility = Visibility.Collapsed;
        ProtectedCursor = null;
        _track.Children.Clear();
        _pieces.Clear();
        _tip.Background = Services.ThemeBrushes.Get(this, "EqSurfaceElevatedBrush");
        _tip.BorderBrush = Services.ThemeBrushes.Get(this, "EqBorderBrush");
        _tipTitle.Foreground = Services.ThemeBrushes.Get(this, "EqTextBrush");
        foreach (var label in _tipLabels)
        {
            label.Foreground = Services.ThemeBrushes.Get(this, "EqTextSecondaryBrush");
        }

        foreach (var value in _tipValues)
        {
            value.Foreground = Services.ThemeBrushes.Get(this, "EqTextBrush");
        }
        if (Segments is not { Count: > 0 } segments || ActualWidth <= 0)
        {
            _popped = [];
            _keys = [];
            return;
        }

        _keys = [.. segments.Select(segment => segment.Key)];
        var usable = Math.Max(0, ActualWidth - Gap * (segments.Count - 1));
        var left = 0d;
        var finals = new List<(double Left, double Width)>();
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            var width = Math.Max(0, segment.Fraction) * usable;
            var last = index == segments.Count - 1;
            var piece = new Border
            {
                Width = width,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(left, 0, 0, 0),
                // Square segments; only the ends of the whole bar are rounded.
                CornerRadius = new CornerRadius(index == 0 ? BarRadius : 0, last ? BarRadius : 0, last ? BarRadius : 0, index == 0 ? BarRadius : 0),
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
            finals.Add((left, width));
            left += width + Gap;
        }

        if (animate)
        {
            // Start every piece where its segment is on screen now (a new one: no width, at its own place), then glide.
            var starts = new List<(double Left, double Width)>();
            for (var i = 0; i < finals.Count; i++)
            {
                starts.Add(before.TryGetValue(_keys[i], out var known) ? known : (finals[i].Left, 0));
            }

            Place(starts, finals, 0);
            _tween.Start(t => Place(starts, finals, t));
        }

        _popped = [.. _pieces.Select(_ => false)];
        _selected = SelectedIndex(segments);
        ApplyState(animate: false);
    }

    /// <summary>Puts every piece between its start and its final left and width (progress 0 to 1; at 1 exactly the final ones).</summary>
    private void Place(List<(double Left, double Width)> starts, List<(double Left, double Width)> finals, double progress)
    {
        for (var i = 0; i < _pieces.Count && i < finals.Count; i++)
        {
            var left = progress >= 1 ? finals[i].Left : starts[i].Left + (finals[i].Left - starts[i].Left) * progress;
            var width = progress >= 1 ? finals[i].Width : starts[i].Width + (finals[i].Width - starts[i].Width) * progress;
            var piece = _pieces[i].Piece;
            piece.Width = Math.Max(0, width);
            piece.Margin = new Thickness(left, 0, 0, 0);
            _pieces[i] = (left, Math.Max(0, width), piece);
        }
    }

    private int SelectedIndex(IReadOnlyList<StackedSegment> segments)
    {
        for (var i = 0; i < segments.Count; i++)
        {
            if (SelectedKey is not null && string.Equals(segments[i].Key, SelectedKey, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void UpdateSelection()
    {
        if (Segments is { } segments && _pieces.Count == segments.Count)
        {
            _selected = SelectedIndex(segments);
            ApplyState(animate: true);
        }
    }

    /// <summary>
    /// The hovered and the selected segments are popped and bright; while either exists every other segment is dimmed. The size change runs
    /// in 100 ms (ease-out growing, ease-in-out back), at once when the system turns animations off.
    /// </summary>
    private void ApplyState(bool animate)
    {
        var anyActive = _hovered >= 0 || _selected >= 0;
        for (var i = 0; i < _pieces.Count; i++)
        {
            var pop = i == _hovered || i == _selected;
            _pieces[i].Piece.Opacity = anyActive && !pop ? 0.55 : 1;
            if (_popped[i] != pop)
            {
                _popped[i] = pop;
                Pop(_pieces[i].Piece, pop, animate);
            }
        }
    }

    private static void Pop(Border piece, bool grow, bool animate)
    {
        if (piece.RenderTransform is not CompositeTransform transform)
        {
            return;
        }

        Canvas.SetZIndex(piece, grow ? 1 : 0);
        PopMotion.Scale(transform, grow ? PopScaleX : 1, grow ? PopScaleY : 1, grow, animate);
    }

    /// <summary>The label colour with the better contrast on this segment: the theme's dark or its light text colour, whichever reads more clearly.</summary>
    private Brush LabelBrush(int colorIndex)
    {
        var dark = ActualTheme == ElementTheme.Light ? "EqTextBrush" : "EqBgBrush";
        var light = ActualTheme == ElementTheme.Light ? "EqBgBrush" : "EqTextBrush";
        var darkBrush = Services.ThemeBrushes.Get(this, dark);
        var lightBrush = Services.ThemeBrushes.Get(this, light);
        if (ChartPalette.Brush(this, colorIndex) is not SolidColorBrush fill
            || darkBrush is not SolidColorBrush darkText
            || lightBrush is not SolidColorBrush lightText)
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

    /// <summary>The segment under a point of the bar (a gap belongs to the segment before it), or -1.</summary>
    private int HitTest(Point point)
    {
        if (_pieces.Count == 0 || point.Y < 0 || point.Y > BarHeight || point.X < 0)
        {
            return -1;
        }

        for (var i = 0; i < _pieces.Count; i++)
        {
            var end = i + 1 < _pieces.Count ? _pieces[i + 1].Left : ActualWidth;
            if (point.X >= _pieces[i].Left && point.X < end)
            {
                return i;
            }
        }

        return -1;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (Segments is not { } segments)
        {
            return;
        }

        var hit = HitTest(e.GetCurrentPoint(_track).Position);
        if (hit < 0)
        {
            HideHover();
            return;
        }

        if (hit != _hovered)
        {
            _hovered = hit;
            ApplyState(animate: true);
        }

        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        var segment = segments[hit];
        _tipDot.Fill = ChartPalette.Brush(this, segment.ColorIndex);
        _tipTitle.Text = segment.Title;
        string[] captions = [SalesCaption, QuantityCaption, ShareCaption];
        string[] values = [segment.Sales, segment.Quantity, segment.Share];
        for (var i = 0; i < captions.Length; i++)
        {
            _tipLabels[i].Text = captions[i];
            _tipValues[i].Text = values[i];
        }
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var centre = _pieces[hit].Left + _pieces[hit].Width / 2;
        Canvas.SetLeft(_tip, Math.Clamp(centre - _tip.DesiredSize.Width / 2, 0, Math.Max(0, ActualWidth - _tip.DesiredSize.Width)));
        // The bar sits at the top of its card, so the card opens below it, over the legend.
        Canvas.SetTop(_tip, BarHeight + TipGap);
        _tip.Visibility = Visibility.Visible;
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        var hit = HitTest(e.GetPosition(_track));
        if (hit >= 0 && Segments is { } segments && hit < segments.Count)
        {
            SegmentInvoked?.Invoke(this, segments[hit]);
        }

        // A tap on the bar is never a tap on "empty space" (which clears a selection).
        e.Handled = true;
    }

    private void HideHover()
    {
        _hovered = -1;
        _tip.Visibility = Visibility.Collapsed;
        ProtectedCursor = null;
        ApplyState(animate: true);
    }
}
