using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Estoq.App.Services;

/// <summary>
/// What <see cref="Controls.CurrencyPicker"/> needs from a view model: the currencies already added, the matches for the typed text, and the
/// add and remove actions. Implemented by the Store settings and by the setup wizard's preferences step.
/// </summary>
public interface ICurrencyPicker : INotifyPropertyChanged
{
    /// <summary>The currencies added so far.</summary>
    ObservableCollection<CurrencyItem> Accepted { get; }

    /// <summary>Currencies matching the typed text, excluding the base and those already added.</summary>
    ObservableCollection<CurrencyItem> Suggestions { get; }

    bool HasAccepted { get; }

    bool HasNoAccepted { get; }

    /// <summary>The hint shown while nothing has been added.</summary>
    string NoAcceptedText { get; }

    void UpdateSuggestions(string? text);

    void AddCurrency(CurrencyItem item);

    void AddBestMatch(string? text);

    void RemoveCurrency(string? code);
}
