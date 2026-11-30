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

    /// <summary>Enter saves the typed rate.</summary>
    private void OnRateKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && RowOf(sender) is { } row)
        {
            ViewModel.CommitRateCommand.Execute(row);
            e.Handled = true;
        }
    }

    /// <summary>Leaving the field without Enter puts the saved rate back.</summary>
    private void OnRateLostFocus(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            ViewModel.RevertRateCommand.Execute(row);
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            ViewModel.RemoveCurrencyCommand.Execute(row);
        }
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ViewModel.UpdateSuggestions(sender.Text);
        }
    }

    private void OnSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is CurrencyItem item)
        {
            ViewModel.AddCurrency(item);
        }

        ClearSearch(sender);
    }

    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        // A picked suggestion is handled in OnSuggestionChosen; Enter on typed text adds the best match.
        if (args.ChosenSuggestion is null)
        {
            ViewModel.AddBestMatch(args.QueryText);
            ClearSearch(sender);
        }
    }

    private void ClearSearch(AutoSuggestBox box)
    {
        box.Text = string.Empty;
        ViewModel.UpdateSuggestions(string.Empty);
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);

    private static RateRowViewModel? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as RateRowViewModel;
}
