using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.Controls;

/// <summary>
/// Shared look of a closed form dropdown (docs/technical/ui-implementation.md, "Closed field" and "Button and selector states").
/// Set <c>Style="{StaticResource EqComboFieldStyle}"</c> on the container <see cref="Border"/> that holds a <see cref="ComboBox"/>.
/// At load the combo is stretched over the whole field (including the 1 px border, so the open list is exactly as wide as the field
/// and lines up with its left and right edges) and a gold <c>StateBorder</c> overlay is drawn on top of it: hover, keyboard focus
/// and an open list show the 2 px gold border without changing the size of the field or moving its content.
/// </summary>
public static class ComboField
{
    /// <summary>Text inset from the field's outer edge (1 px border + 16 px, as the other inputs).</summary>
    private const double TextInset = 17;

    public static readonly DependencyProperty IsFieldProperty = DependencyProperty.RegisterAttached(
        "IsField", typeof(bool), typeof(ComboField), new PropertyMetadata(false, OnIsFieldChanged));

    public static bool GetIsField(DependencyObject element) => (bool)element.GetValue(IsFieldProperty);

    public static void SetIsField(DependencyObject element, bool value) => element.SetValue(IsFieldProperty, value);

    private static void OnIsFieldChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Border border && (bool)e.NewValue)
        {
            border.Loaded += OnLoaded;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var border = (Border)sender;
        border.Loaded -= OnLoaded;
        if (border.Child is not ComboBox combo)
        {
            return;
        }

        var overlay = new Border
        {
            BorderBrush = (Brush)Application.Current.Resources["EqGoldBrush"],
            BorderThickness = (Thickness)Application.Current.Resources["EqStateBorderThickness"],
            CornerRadius = border.CornerRadius,
            Opacity = 0,
            IsHitTestVisible = false,
        };

        // The combo and the overlay cover the full outer bounds of the field (the container's 1 px border included).
        var edge = border.BorderThickness;
        var grid = new Grid { Margin = new Thickness(-edge.Left, -edge.Top, -edge.Right, -edge.Bottom) };
        border.Child = null;
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        combo.VerticalAlignment = VerticalAlignment.Stretch;
        combo.VerticalContentAlignment = VerticalAlignment.Center;
        combo.Padding = new Thickness(TextInset, 0, 0, 0);
        grid.Children.Add(combo);
        grid.Children.Add(overlay);
        border.Child = grid;

        var hover = false;
        var open = false;
        var focus = false;
        void Update() => overlay.Opacity = combo.IsEnabled && (hover || open || focus) ? 1 : 0;

        grid.PointerEntered += (_, _) => { hover = true; Update(); };
        grid.PointerExited += (_, _) => { hover = false; Update(); };
        grid.PointerCanceled += (_, _) => { hover = false; Update(); };
        combo.DropDownOpened += (_, _) => { open = true; Update(); };
        combo.DropDownClosed += (_, _) => { open = false; Update(); };
        combo.GotFocus += (_, _) => { focus = combo.FocusState == FocusState.Keyboard; Update(); };
        combo.LostFocus += (_, _) => { focus = false; Update(); };
        combo.IsEnabledChanged += (_, _) => Update();
    }
}
