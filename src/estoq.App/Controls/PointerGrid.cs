using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Estoq.App.Controls;

/// <summary>
/// A Grid that shows the hand cursor, for a row or card the user can click (a brand of the top brands, an entry of a legend). With <see cref="Pops"/> it also
/// pops on hover: the row grows a hair and a <see cref="ShareBar"/> inside it grows thicker, by a render transform only, so nothing around it moves.
/// </summary>
public sealed partial class PointerGrid : Grid
{
    public static readonly DependencyProperty PopsProperty =
        DependencyProperty.Register(nameof(Pops), typeof(bool), typeof(PointerGrid), new PropertyMetadata(false));

    /// <summary>
    /// The opacity the row should have (a row is dimmed while another one is selected). Bind this instead of Opacity: a change fades in 100 ms, the first value
    /// and "animations off" apply at once.
    /// </summary>
    public static readonly DependencyProperty DimOpacityProperty =
        DependencyProperty.Register(nameof(DimOpacity), typeof(double), typeof(PointerGrid), new PropertyMetadata(1d, (d, e) => ((PointerGrid)d).OnDimChanged((double)e.NewValue)));

    private const double RowScale = 1.015;
    private const double BarScaleY = 1.35;

    private ShareBar? _bar;
    private bool _dimmedOnce;

    public PointerGrid()
    {
        RenderTransformOrigin = new Point(0.5, 0.5);
        PointerEntered += (_, _) =>
        {
            // The hand cursor is set when the pointer first comes over the row, not while the element is being created.
            ProtectedCursor ??= InputSystemCursor.Create(InputSystemCursorShape.Hand);
            Pop(true);
        };
        PointerExited += (_, _) => Pop(false);
        Unloaded += (_, _) => Rest();
    }

    public double DimOpacity
    {
        get => (double)GetValue(DimOpacityProperty);
        set => SetValue(DimOpacityProperty, value);
    }

    private void OnDimChanged(double opacity)
    {
        if (!_dimmedOnce || !Motion.Enabled)
        {
            Opacity = opacity;
            _dimmedOnce = true;
            return;
        }

        PopMotion.Fade(this, opacity, opacity >= Opacity);
    }

    /// <summary>True to pop on hover.</summary>
    public bool Pops
    {
        get => (bool)GetValue(PopsProperty);
        set => SetValue(PopsProperty, value);
    }

    private void Pop(bool grow)
    {
        if (!Pops)
        {
            return;
        }

        PopMotion.Scale(Transform(this), grow ? RowScale : 1, grow ? RowScale : 1, grow);
        if (FindBar() is { } bar)
        {
            bar.RenderTransformOrigin = new Point(0.5, 0.5);
            PopMotion.Scale(Transform(bar), 1, grow ? BarScaleY : 1, grow);
        }
    }

    private void Rest()
    {
        if (RenderTransform is CompositeTransform row)
        {
            PopMotion.Scale(row, 1, 1, false, animate: false);
        }

        if (_bar?.RenderTransform is CompositeTransform bar)
        {
            PopMotion.Scale(bar, 1, 1, false, animate: false);
        }
    }

    private static CompositeTransform Transform(UIElement element)
    {
        if (element.RenderTransform is not CompositeTransform transform)
        {
            transform = new CompositeTransform();
            element.RenderTransform = transform;
        }

        return transform;
    }

    private ShareBar? FindBar() => _bar ??= Find(this);

    private static ShareBar? Find(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ShareBar bar)
            {
                return bar;
            }

            if (Find(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
