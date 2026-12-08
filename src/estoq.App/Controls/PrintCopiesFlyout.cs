using Estoq.Core.Labels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Controls;

/// <summary>
/// The "how many labels?" flyout of a variant's print icon: a quantity stepper (1 to <see cref="LabelCopies.Max"/>) and a Print button.
/// Opens under the icon; Enter prints, Esc and a click outside close it (docs/features/label-printing.md).
/// </summary>
public static class PrintCopiesFlyout
{
    /// <summary>Opens the flyout under <paramref name="anchor"/>; <paramref name="print"/> receives the chosen number of labels.</summary>
    public static void Show(FrameworkElement anchor, Action<int> print)
    {
        var resources = Application.Current.Resources;
        var copies = 1;
        var input = new TextBox
        {
            Text = "1",
            MaxLength = 3,
            Width = 56,
            Height = 34,
            Padding = new Thickness(0, 6, 0, 6),
            BorderThickness = new Thickness(0),
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } },
            FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)resources["EqUiFontSemiBold"],
            FontSize = (double)resources["EqFontMd"],
            Background = (Microsoft.UI.Xaml.Media.Brush)resources["EqSurfaceBrush"],
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(input, Services.Loc.Get("Labels_Copies"));

        Button Step(string glyph, string name, int delta)
        {
            var icon = new FontIcon
            {
                Glyph = glyph,
                FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)resources["EqIconFont"],
                FontSize = (double)resources["EqFontXl"],
            };
            var button = new Button
            {
                Style = (Style)resources["EqSecondaryButtonStyle"],
                MinWidth = 0,
                Width = 32,
                Height = 34,
                Padding = new Thickness(0),
                Content = icon,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) => Set(copies + delta);
            return button;
        }

        void Set(int value)
        {
            copies = Math.Clamp(value, 1, LabelCopies.Max);
            input.Text = copies.ToString();
            input.SelectionStart = input.Text.Length;
        }

        // Only digits: anything else is dropped and the last valid value stays; an empty field counts as 1 when printing.
        input.TextChanging += (box, args) =>
        {
            var digits = new string(box.Text.Where(char.IsAsciiDigit).ToArray());
            if (digits != box.Text)
            {
                box.Text = digits;
                box.SelectionStart = digits.Length;
            }

            copies = digits.Length == 0 ? 1 : Math.Clamp(int.Parse(digits), 1, LabelCopies.Max);
        };
        input.GotFocus += (_, _) => input.SelectAll();

        var flyout = new Flyout
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight,
            FlyoutPresenterStyle = (Style)resources["EqDropdownFlyoutPresenterStyle"],
        };
        var printButton = new Button
        {
            Style = (Style)resources["EqPrimaryButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Services.Loc.Get("Labels_PrintShort"),
        };
        void Confirm()
        {
            flyout.Hide();
            print(copies);
        }

        printButton.Click += (_, _) => Confirm();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                Confirm();
            }
        };

        var stepper = new Grid { ColumnSpacing = 1, HorizontalAlignment = HorizontalAlignment.Center };
        stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var minus = Step("", Services.Loc.Get("Pos_QtyDecrease"), -1);
        var plus = Step("", Services.Loc.Get("Pos_QtyIncrease"), 1);
        Grid.SetColumn(input, 1);
        Grid.SetColumn(plus, 2);
        stepper.Children.Add(minus);
        stepper.Children.Add(input);
        stepper.Children.Add(plus);

        flyout.Content = new StackPanel
        {
            Spacing = 10,
            Width = 190,
            Children =
            {
                new TextBlock
                {
                    Text = Services.Loc.Get("Labels_Copies"),
                    Style = (Style)resources["EqLabelStyle"],
                    FontWeight = FontWeights.SemiBold,
                },
                stepper,
                printButton,
            },
        };
        flyout.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        flyout.ShowAt(anchor);
    }
}
