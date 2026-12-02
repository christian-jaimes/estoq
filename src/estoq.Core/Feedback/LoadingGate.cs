namespace Estoq.Core.Feedback;

/// <summary>Runs a callback once after a delay; the UI supplies a timer-based one, tests supply a fake.</summary>
public interface IDelayScheduler
{
    /// <summary>Calls <paramref name="callback"/> after <paramref name="delay"/> unless the returned handle is disposed first.</summary>
    IDisposable Schedule(TimeSpan delay, Action callback);
}

/// <summary>
/// Decides when a loading indicator is shown (docs/technical/ui-implementation.md, "Loading states"). Work that finishes quickly shows
/// nothing, so fast actions never flash a spinner. Work still running after <see cref="ShowAfter"/> shows the indicator, and once shown it
/// stays at least <see cref="MinimumVisible"/> so it never blinks. Several overlapping operations share one indicator. UI thread only.
/// </summary>
public sealed class LoadingGate
{
    public static readonly TimeSpan DefaultShowAfter = TimeSpan.FromMilliseconds(400);

    public static readonly TimeSpan DefaultMinimumVisible = TimeSpan.FromMilliseconds(500);

    private readonly IDelayScheduler _scheduler;
    private readonly Func<DateTimeOffset> _clock;
    private int _running;
    private DateTimeOffset _shownAt;
    private IDisposable? _showTimer;
    private IDisposable? _hideTimer;

    public LoadingGate(IDelayScheduler scheduler, Func<DateTimeOffset> clock, TimeSpan? showAfter = null, TimeSpan? minimumVisible = null)
    {
        _scheduler = scheduler;
        _clock = clock;
        ShowAfter = showAfter ?? DefaultShowAfter;
        MinimumVisible = minimumVisible ?? DefaultMinimumVisible;
    }

    public TimeSpan ShowAfter { get; }

    public TimeSpan MinimumVisible { get; }

    /// <summary>True while the indicator should be on screen.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>True while any operation is still running, shown or not.</summary>
    public bool IsRunning => _running > 0;

    public event EventHandler? Changed;

    /// <summary>Marks the start of an operation. Dispose the result when it ends (also on failure).</summary>
    public IDisposable Begin()
    {
        _running++;
        _hideTimer?.Dispose();
        _hideTimer = null;
        if (!IsVisible && _showTimer is null)
        {
            _showTimer = _scheduler.Schedule(ShowAfter, Show);
        }

        return new Scope(this);
    }

    private void Show()
    {
        _showTimer = null;
        if (_running == 0 || IsVisible)
        {
            return;
        }

        IsVisible = true;
        _shownAt = _clock();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void End()
    {
        if (_running == 0)
        {
            return;
        }

        _running--;
        if (_running > 0)
        {
            return;
        }

        // Finished before the delay: it was never shown, so there is nothing to hide.
        _showTimer?.Dispose();
        _showTimer = null;
        if (!IsVisible)
        {
            return;
        }

        var remaining = MinimumVisible - (_clock() - _shownAt);
        if (remaining <= TimeSpan.Zero)
        {
            Hide();
        }
        else
        {
            _hideTimer = _scheduler.Schedule(remaining, Hide);
        }
    }

    private void Hide()
    {
        _hideTimer = null;
        if (_running > 0 || !IsVisible)
        {
            return;
        }

        IsVisible = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops everything at once (sign-out): no indicator, nothing running.</summary>
    public void Reset()
    {
        _showTimer?.Dispose();
        _hideTimer?.Dispose();
        _showTimer = null;
        _hideTimer = null;
        _running = 0;
        if (IsVisible)
        {
            IsVisible = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class Scope(LoadingGate owner) : IDisposable
    {
        private bool _ended;

        public void Dispose()
        {
            if (_ended)
            {
                return;
            }

            _ended = true;
            owner.End();
        }
    }
}
