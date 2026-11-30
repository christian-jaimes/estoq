using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Controls;

/// <summary>The keyboard hint row at the bottom of a search results dropdown (Navigate, Select, Close). See "Search fields" in docs/technical/ui-implementation.md.</summary>
public sealed partial class SearchResultsFooter : UserControl
{
    public SearchResultsFooter()
    {
        InitializeComponent();
    }
}
