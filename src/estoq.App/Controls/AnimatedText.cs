using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.Controls;

/// <summary>
/// Text that animates when it changes. With a <see cref="Number"/> and a <see cref="Formatter"/> the shown figure counts from the value on screen to the new
/// one (the formatting is applied to every in-between value, so a currency or a thousands separator stay right, and it ends exactly on the final text);
/// a new target while counting restarts from the value shown. Without a number, a changed <see cref="Text"/> cross-fades in. Nothing animates the first
/// value. (TextBlock is sealed, so this wraps one; <see cref="TextStyle"/> is its style.)
/// </summary>
public sealed partial class AnimatedText : Grid
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(AnimatedText), new PropertyMetadata(string.Empty, (d, e) => ((AnimatedText)d).OnTextChanged((string)e.NewValue)));

    public static readonly DependencyProperty NumberProperty =
        DependencyProperty.Register(nameof(Number), typeof(double), typeof(AnimatedText), new PropertyMetadata(double.NaN, (d, e) => ((AnimatedText)d).OnNumberChanged((double)e.NewValue)));

    public static readonly DependencyProperty TextStyleProperty =
        DependencyProperty.Register(nameof(TextStyle), typeof(Style), typeof(AnimatedText), new PropertyMetadata(null, (d, e) => ((AnimatedText)d)._block.Style = (Style?)e.NewValue));

    public static readonly DependencyProperty TextFontSizeProperty =
        DependencyProperty.Register(nameof(TextFontSize), typeof(double), typeof(AnimatedText), new PropertyMetadata(0d, (d, e) => ((AnimatedText)d).ApplyFontSize((double)e.NewValue)));

    public static readonly DependencyProperty TextForegroundProperty =
        DependencyProperty.Register(nameof(TextForeground), typeof(Brush), typeof(AnimatedText), new PropertyMetadata(null, (d, e) => ((AnimatedText)d).ApplyForeground((Brush?)e.NewValue)));

    private readonly TextBlock _block = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Tween _tween = new();
    private double _shown = double.NaN;
    private Func<double, string>? _formatter;

    public AnimatedText()
    {
        Children.Add(_block);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The figure to show (NaN: show <see cref="Text"/> instead).</summary>
    public double Number
    {
        get => (double)GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

    /// <summary>Writes a number as text. A plain property (a delegate is not a dependency value); setting it shows the figure again in the new format.</summary>
    public Func<double, string>? Formatter
    {
        get => _formatter;
        set
        {
            _formatter = value;
            OnFormatterChanged();
        }
    }

    public Style? TextStyle
    {
        get => (Style?)GetValue(TextStyleProperty);
        set => SetValue(TextStyleProperty, value);
    }

    /// <summary>A font size overriding the style's (0 keeps the style's).</summary>
    public double TextFontSize
    {
        get => (double)GetValue(TextFontSizeProperty);
        set => SetValue(TextFontSizeProperty, value);
    }

    /// <summary>A foreground overriding the style's (null keeps the style's).</summary>
    public Brush? TextForeground
    {
        get => (Brush?)GetValue(TextForegroundProperty);
        set => SetValue(TextForegroundProperty, value);
    }

    private string Format(double value) => _formatter is { } format ? format(value) : value.ToString("N0");

    private void OnTextChanged(string text)
    {
        if (!double.IsNaN(Number))
        {
            return;
        }

        var changed = _block.Text.Length > 0 && !string.Equals(_block.Text, text, StringComparison.Ordinal);
        _block.Text = text;
        if (changed && Motion.Enabled)
        {
            _block.Opacity = 0.35;
            PopMotion.Fade(_block, 1, true);
        }
    }

    private void OnNumberChanged(double target)
    {
        _tween.Stop();
        if (double.IsNaN(target))
        {
            _shown = double.NaN;
            _block.Text = Text;
            return;
        }

        if (double.IsNaN(_shown) || !Motion.Enabled)
        {
            Show(target);
            return;
        }

        var from = _shown;
        _tween.Start(t => Show(t >= 1 ? target : from + (target - from) * t));
    }

    private void OnFormatterChanged()
    {
        if (!double.IsNaN(_shown))
        {
            _block.Text = Format(_shown);
        }
    }

    private void Show(double value)
    {
        _shown = value;
        _block.Text = Format(value);
    }

    private void ApplyFontSize(double size)
    {
        if (size > 0)
        {
            _block.FontSize = size;
        }
    }

    private void ApplyForeground(Brush? brush)
    {
        if (brush is null)
        {
            _block.ClearValue(TextBlock.ForegroundProperty);
        }
        else
        {
            _block.Foreground = brush;
        }
    }
}
