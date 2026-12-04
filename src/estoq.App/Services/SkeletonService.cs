using Estoq.Core.Feedback;

namespace Estoq.App.Services;

/// <summary>
/// Remembers how long each screen took to load, so <see cref="Controls.SkeletonLayer"/> knows whether a skeleton is worth showing
/// (docs/technical/ui-implementation.md, "Skeleton screens"). Sign-out forgets everything: the next open of each screen is cold again.
/// </summary>
public interface ISkeletonService
{
    bool ShouldShow(string screen);

    void Record(string screen, TimeSpan loadDuration);

    /// <summary>True while a bigger skeleton (the shell's) already covers the window, so a screen opened underneath loads without its own.</summary>
    bool IsCovered { get; set; }

    /// <summary>Marks that a skeleton went up before the next screen's own (sign-in, then the shell), so the pair counts as one wait.</summary>
    void BeginChain();

    /// <summary>How long the chain has been on screen so far (zero when none), and ends it. The next skeleton carries on from there instead of starting over.</summary>
    TimeSpan TakeChain();
}

public sealed class SkeletonService : ISkeletonService, IScreenReset
{
    private readonly SkeletonPolicy _policy = new();

    private long? _chainStart;

    public bool IsCovered { get; set; }

    public void BeginChain() => _chainStart ??= System.Diagnostics.Stopwatch.GetTimestamp();

    public TimeSpan TakeChain()
    {
        var elapsed = _chainStart is { } start ? System.Diagnostics.Stopwatch.GetElapsedTime(start) : TimeSpan.Zero;
        _chainStart = null;
        return elapsed;
    }

    public bool ShouldShow(string screen) => _policy.ShouldShow(screen);

    public void Record(string screen, TimeSpan loadDuration) => _policy.Record(screen, loadDuration);

    public void ResetForSignOut()
    {
        IsCovered = false;
        _chainStart = null;
        _policy.Reset();
    }
}
