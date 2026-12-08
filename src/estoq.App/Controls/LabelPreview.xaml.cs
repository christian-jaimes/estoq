using Estoq.Core.Labels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Text;

namespace Estoq.App.Controls;

/// <summary>
/// A mock-up of one sticker drawn from a <see cref="LabelLayout"/>, the same boxes the printer uses, so the text, the lines that fit and the barcode
/// match what prints. Set <see cref="Layout"/> whenever the choices change; the sticker is drawn to scale (300 px wide).
/// </summary>
public sealed partial class LabelPreview : UserControl
{
    public static readonly DependencyProperty LayoutProperty = DependencyProperty.Register(
        nameof(Layout), typeof(LabelLayout), typeof(LabelPreview), new PropertyMetadata(null, (d, _) => ((LabelPreview)d).Draw()));

    /// <summary>The widest the drawn sticker gets, in pixels.</summary>
    private const double TargetWidth = 300;

    public LabelPreview()
    {
        InitializeComponent();
    }

    public LabelLayout? Layout
    {
        get => (LabelLayout?)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    private void Draw()
    {
        Surface.Children.Clear();
        if (Layout is not { } layout)
        {
            Paper.Visibility = Visibility.Collapsed;
            return;
        }

        Paper.Visibility = Visibility.Visible;
        var scale = TargetWidth / layout.Size.WidthMm;
        Surface.Width = layout.Size.WidthMm * scale;
        Surface.Height = layout.Size.HeightMm * scale;
        var ink = InkSwatch.Fill;

        foreach (var text in layout.Texts)
        {
            var block = new TextBlock
            {
                Text = text.Text,
                FontSize = Math.Max(4, text.FontMm * scale),
                FontWeight = text.Bold ? FontWeights.Bold : FontWeights.Normal,
                Foreground = ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Width = text.Box.Width * scale,
                TextAlignment = text.Align switch { LabelAlign.Center => TextAlignment.Center, LabelAlign.Right => TextAlignment.Right, _ => TextAlignment.Left },
            };
            Canvas.SetLeft(block, text.Box.X * scale);
            Canvas.SetTop(block, text.Box.Y * scale);
            Surface.Children.Add(block);
        }

        if (layout.BarcodeBox is { } box && layout.Barcode is { } barcode)
        {
            var module = box.Width / (barcode.Count + (2 * LabelLayout.QuietModules)) * scale;
            var left = (box.X * scale) + (((box.Width * scale) - (barcode.Count * module)) / 2);
            var run = -1;
            for (var i = 0; i <= barcode.Count; i++)
            {
                var isBar = i < barcode.Count && barcode.Bars[i];
                if (isBar && run < 0)
                {
                    run = i;
                }
                else if (!isBar && run >= 0)
                {
                    var bar = new Rectangle { Width = (i - run) * module, Height = box.Height * scale, Fill = ink };
                    Canvas.SetLeft(bar, left + (run * module));
                    Canvas.SetTop(bar, box.Y * scale);
                    Surface.Children.Add(bar);
                    run = -1;
                }
            }
        }
    }
}
