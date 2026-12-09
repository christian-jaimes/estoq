using Estoq.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Controls;

/// <summary>
/// The "Also accepted" currency picker: a <see cref="SearchLookup"/> to find a currency and the added ones as removable chips. Set
/// <see cref="Picker"/> to the host's view model; the host puts its own label above. Used by Settings > Store and the setup wizard, so both
/// behave and look the same.
/// </summary>
public sealed partial class CurrencyPicker : UserControl
{
    public static readonly DependencyProperty PickerProperty = DependencyProperty.Register(
        nameof(Picker), typeof(ICurrencyPicker), typeof(CurrencyPicker), new PropertyMetadata(null, (d, _) => ((CurrencyPicker)d).Bindings.Update()));

    public CurrencyPicker()
    {
        InitializeComponent();
    }

    /// <summary>The view model that owns the added currencies and the search.</summary>
    public ICurrencyPicker? Picker
    {
        get => (ICurrencyPicker?)GetValue(PickerProperty);
        set => SetValue(PickerProperty, value);
    }

    private void OnSearchTextChanged(SearchLookup sender, EventArgs args) => Picker?.UpdateSuggestions(sender.Text);

    private void OnSuggestionChosen(SearchLookup sender, SearchSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is CurrencyItem item)
        {
            Picker?.AddCurrency(item);
        }

        ClearSearch(sender);
    }

    private void OnQuerySubmitted(SearchLookup sender, SearchQuerySubmittedEventArgs args)
    {
        // A picked suggestion is handled in OnSuggestionChosen; Enter on typed text adds the best match.
        if (args.ChosenSuggestion is null)
        {
            Picker?.AddBestMatch(args.QueryText);
            ClearSearch(sender);
        }
    }

    private void OnRemoveCurrency(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string code })
        {
            Picker?.RemoveCurrency(code);
        }
    }

    /// <summary>Chip hover: the 2 px gold overlay (second child) fades in; nothing moves.</summary>
    private void OnChipPointerEntered(object sender, PointerRoutedEventArgs e) => SetChipHover(sender, 1);

    private void OnChipPointerExited(object sender, PointerRoutedEventArgs e) => SetChipHover(sender, 0);

    private static void SetChipHover(object sender, double opacity)
    {
        if (sender is Grid { Children.Count: > 1 } grid)
        {
            grid.Children[1].Opacity = opacity;
        }
    }

    private void ClearSearch(SearchLookup box)
    {
        box.Text = string.Empty;
        Picker?.UpdateSuggestions(string.Empty);
    }
}
