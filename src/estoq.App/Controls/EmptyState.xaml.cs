using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Estoq.App.Controls;

/// <summary>
/// The shared empty state: icon tile, title, hint and an optional action. Set <see cref="Glyph"/> (a Material Symbols code point from
/// <c>Assets/Fonts/codepoints.txt</c>), <see cref="Title"/> and <see cref="Hint"/> from Strings.resx (EN + ES); never literal text. Put an action
/// (a link or button) inside the element. Show and hide it with <c>Visibility</c> like any other element.
/// </summary>
[ContentProperty(Name = nameof(Action))]
public sealed partial class EmptyState : UserControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(EmptyState), new PropertyMetadata(string.Empty, (d, e) => ((EmptyState)d).Icon.Glyph = (string)e.NewValue));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(EmptyState), new PropertyMetadata(string.Empty, (d, _) => ((EmptyState)d).UpdateTexts()));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint), typeof(string), typeof(EmptyState), new PropertyMetadata(string.Empty, (d, _) => ((EmptyState)d).UpdateTexts()));

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact), typeof(bool), typeof(EmptyState), new PropertyMetadata(false, (d, _) => ((EmptyState)d).ApplySize()));

    public static readonly DependencyProperty IsInlineProperty = DependencyProperty.Register(
        nameof(IsInline), typeof(bool), typeof(EmptyState), new PropertyMetadata(false, (d, _) => ((EmptyState)d).ApplySize()));

    public static readonly DependencyProperty ActionProperty = DependencyProperty.Register(
        nameof(Action), typeof(object), typeof(EmptyState), new PropertyMetadata(null, (d, e) => ((EmptyState)d).ActionPresenter.Content = e.NewValue));

    public EmptyState()
    {
        InitializeComponent();
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    /// <summary>The smaller variant (56 px tile) for small areas. The default is the POS size (80 px tile).</summary>
    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>
    /// Icon beside the text instead of above it (48 px tile, left-aligned text), for short areas such as a table body one or two rows high.
    /// Implies the compact type size.
    /// </summary>
    public bool IsInline
    {
        get => (bool)GetValue(IsInlineProperty);
        set => SetValue(IsInlineProperty, value);
    }

    /// <summary>Optional action under the hint, for example a "Clear filters" link.</summary>
    public object? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    private void UpdateTexts()
    {
        TitleText.Text = Title;
        TitleText.Visibility = string.IsNullOrEmpty(Title) ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = Hint;
        HintText.Visibility = string.IsNullOrEmpty(Hint) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplySize()
    {
        var resources = Application.Current.Resources;
        var compact = IsCompact || IsInline;
        var size = IsInline ? 48d : compact ? 56d : 80d;
        Tile.Width = size;
        Tile.Height = size;
        Tile.CornerRadius = new CornerRadius(size / 2);
        Icon.FontSize = IsInline ? 24 : compact ? 28 : 40;
        TitleText.FontSize = (double)resources[compact ? "EqFontMd" : "EqFontXl"];

        Root.Orientation = IsInline ? Orientation.Horizontal : Orientation.Vertical;
        Root.MaxWidth = IsInline ? 520 : 320;
        Root.Spacing = IsInline ? 16 : compact ? 8 : 12;
        TextStack.Spacing = IsInline ? 4 : compact ? 8 : 12;
        Tile.VerticalAlignment = VerticalAlignment.Center;
        var align = IsInline ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        var textAlign = IsInline ? TextAlignment.Left : TextAlignment.Center;
        TitleText.HorizontalAlignment = align;
        TitleText.TextAlignment = textAlign;
        HintText.HorizontalAlignment = align;
        HintText.TextAlignment = textAlign;
        ActionPresenter.HorizontalAlignment = align;
    }
}
