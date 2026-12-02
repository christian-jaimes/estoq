using Estoq.App.Services;
using Estoq.App.Controls;
using Estoq.App.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Estoq.App.Views.Settings;

/// <summary>The Exchange rates section of the Settings pop-up. All behaviour lives in <see cref="ExchangeRatesViewModel"/>.</summary>
public sealed partial class RatesSection : UserControl
{
    public RatesSection()
    {
        ViewModel = App.Current.Services.GetRequiredService<ExchangeRatesViewModel>();
        InitializeComponent();
    }

    public ExchangeRatesViewModel ViewModel { get; }

    public static bool Not(bool value) => !value;

    // Rate field state: the gold overlay (second child of the field's grid) shows while hovered or focused.
    private readonly HashSet<Grid> _hovered = [];
    private readonly HashSet<Grid> _focused = [];

    private void OnRateFieldPointerEntered(object sender, PointerRoutedEventArgs e) => SetFieldState(FieldGrid(sender), _hovered, true);

    private void OnRateFieldPointerExited(object sender, PointerRoutedEventArgs e) => SetFieldState(FieldGrid(sender), _hovered, false);

    private void OnRateGotFocus(object sender, RoutedEventArgs e) => SetFieldState(FieldGrid(sender), _focused, true);

    private static Grid? FieldGrid(object sender) => sender switch
    {
        Border { Child: Grid grid } => grid,
        FrameworkElement { Parent: Grid grid } => grid,
        _ => null,
    };

    private void SetFieldState(Grid? grid, HashSet<Grid> set, bool on)
    {
        if (grid is null || grid.Children.Count < 2)
        {
            return;
        }

        if (on)
        {
            set.Add(grid);
        }
        else
        {
            set.Remove(grid);
        }

        grid.Children[1].Opacity = _hovered.Contains(grid) || _focused.Contains(grid) ? 1 : 0;
    }

    /// <summary>Leaving a field keeps what was typed; Save changes saves every edited rate together.</summary>
    private void OnRateLostFocus(object sender, RoutedEventArgs e)
    {
        SetFieldState(FieldGrid(sender), _focused, false);
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            ViewModel.RemoveCurrencyCommand.Execute(row);
        }
    }

    private void OnSearchTextChanged(SearchLookup sender, EventArgs args) => ViewModel.UpdateSuggestions(sender.Text);

    private void OnSuggestionChosen(SearchLookup sender, SearchSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is CurrencyItem item)
        {
            ViewModel.AddCurrency(item);
        }

        ClearSearch(sender);
    }

    private void OnQuerySubmitted(SearchLookup sender, SearchQuerySubmittedEventArgs args)
    {
        // A picked suggestion is handled in OnSuggestionChosen; Enter on typed text adds the best match.
        if (args.ChosenSuggestion is null)
        {
            ViewModel.AddBestMatch(args.QueryText);
            ClearSearch(sender);
        }
    }

    private void ClearSearch(SearchLookup box)
    {
        box.Text = string.Empty;
        ViewModel.UpdateSuggestions(string.Empty);
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    private static RateRowViewModel? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as RateRowViewModel;
}
