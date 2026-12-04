namespace Estoq.Core.Feedback;

/// <summary>
/// Decides when a screen shows its skeleton placeholder instead of its content (docs/technical/ui-implementation.md, "Skeleton screens"). It follows
/// the loading standard of <see cref="LoadingGate"/>: work that is quick shows nothing, slow work shows a placeholder that then stays at least
/// <see cref="MinimumVisible"/> so it never blinks. The first open of a screen has no measurement yet, so it counts as slow (the data is cold);
/// every later open shows the skeleton only if the last load took <see cref="SlowAfter"/> or longer. Sign-out forgets the measurements.
/// </summary>
public sealed class SkeletonPolicy
{
    /// <summary>A load at least this long is slow enough to deserve a skeleton next time.</summary>
    public static readonly TimeSpan SlowAfter = LoadingGate.DefaultShowAfter;

    /// <summary>Once shown, a skeleton stays on screen at least this long.</summary>
    public static readonly TimeSpan MinimumVisible = LoadingGate.DefaultMinimumVisible;

    private readonly Dictionary<string, TimeSpan> _lastLoad = new(StringComparer.Ordinal);

    /// <summary>True when <paramref name="screen"/> has never been loaded since sign-in, or its last load was slow.</summary>
    public bool ShouldShow(string screen) => !_lastLoad.TryGetValue(screen, out var last) || last >= SlowAfter;

    /// <summary>Remembers how long the data of <paramref name="screen"/> took to load (the work itself, not the time the skeleton stayed up).</summary>
    public void Record(string screen, TimeSpan loadDuration) => _lastLoad[screen] = loadDuration;

    /// <summary>How much longer a skeleton that has been visible for <paramref name="shownFor"/> must stay up (zero once it has been up long enough).</summary>
    public static TimeSpan RemainingVisible(TimeSpan shownFor) => shownFor >= MinimumVisible ? TimeSpan.Zero : MinimumVisible - shownFor;

    /// <summary>Forgets every measurement (sign-out): the next open of each screen is cold again.</summary>
    public void Reset() => _lastLoad.Clear();
}
