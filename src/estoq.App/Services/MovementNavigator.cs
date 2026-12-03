namespace Estoq.App.Services;

/// <summary>
/// Opens the Movements page with one movement selected and its detail card open. Other features call <see cref="Open"/>:
/// a notification about a stock adjustment, a return or a new product leads here. The movement id is the stock movements table's
/// <c>movement_id</c> (for example "MOV-10153"); an id that is not listed is ignored. <see cref="OpenForProduct"/> opens the page narrowed to one
/// product's movements (the Inventory detail's History tab).
/// </summary>
public interface IMovementNavigator
{
    /// <summary>Shows the Movements page with this movement selected. When the page is already showing, it selects the movement at once.</summary>
    void Open(string movementId);

    /// <summary>Shows the Movements page with only the movements of the product named <paramref name="productName"/> (the page's search is filled with it, so "Clear all" brings the full list back).</summary>
    void OpenForProduct(string productName);

    /// <summary>The id waiting for the page to select, once; null when none is waiting.</summary>
    string? TakePending();

    /// <summary>The product name waiting for the page to search for, once; null when none is waiting.</summary>
    string? TakePendingSearch();

    /// <summary>Raised when <see cref="Open"/> is called while the page is already showing.</summary>
    event EventHandler? TargetRequested;
}

public sealed class MovementNavigator : IMovementNavigator, IScreenReset
{
    private readonly INavigationService _navigation;
    private string? _pending;
    private string? _pendingSearch;

    public MovementNavigator(INavigationService navigation) => _navigation = navigation;

    public event EventHandler? TargetRequested;

    public void Open(string movementId)
    {
        if (string.IsNullOrWhiteSpace(movementId))
        {
            return;
        }

        _pending = movementId.Trim();
        _pendingSearch = null;
        Show();
    }

    public void OpenForProduct(string productName)
    {
        if (string.IsNullOrWhiteSpace(productName))
        {
            return;
        }

        _pendingSearch = productName.Trim();
        _pending = null;
        Show();
    }

    private void Show()
    {
        if (_navigation.Current == AppRoute.Movements)
        {
            TargetRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            // The page takes the pending id or search when it opens.
            _navigation.NavigateTo(AppRoute.Movements);
        }
    }

    /// <summary>A movement still waiting for the page must not open for the next user.</summary>
    public void ResetForSignOut()
    {
        _pending = null;
        _pendingSearch = null;
    }

    public string? TakePending()
    {
        var id = _pending;
        _pending = null;
        return id;
    }

    public string? TakePendingSearch()
    {
        var search = _pendingSearch;
        _pendingSearch = null;
        return search;
    }
}
