namespace Estoq.App.Services;

/// <summary>
/// Opens the Movements page with one movement selected and its detail card open. Other features call <see cref="Open"/>:
/// a notification about a stock adjustment, a return or a new product leads here. The movement id is the stock movements table's
/// <c>movement_id</c> (for example "MOV-10153"); an id that is not listed is ignored.
/// </summary>
public interface IMovementNavigator
{
    /// <summary>Shows the Movements page with this movement selected. When the page is already showing, it selects the movement at once.</summary>
    void Open(string movementId);

    /// <summary>The id waiting for the page to select, once; null when none is waiting.</summary>
    string? TakePending();

    /// <summary>Raised when <see cref="Open"/> is called while the page is already showing.</summary>
    event EventHandler? TargetRequested;
}

public sealed class MovementNavigator : IMovementNavigator, IScreenReset
{
    private readonly INavigationService _navigation;
    private string? _pending;

    public MovementNavigator(INavigationService navigation) => _navigation = navigation;

    public event EventHandler? TargetRequested;

    public void Open(string movementId)
    {
        if (string.IsNullOrWhiteSpace(movementId))
        {
            return;
        }

        _pending = movementId.Trim();
        if (_navigation.Current == AppRoute.Movements)
        {
            TargetRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            // The page takes the pending id when it opens.
            _navigation.NavigateTo(AppRoute.Movements);
        }
    }

    /// <summary>A movement still waiting for the page must not open for the next user.</summary>
    public void ResetForSignOut() => _pending = null;

    public string? TakePending()
    {
        var id = _pending;
        _pending = null;
        return id;
    }
}
