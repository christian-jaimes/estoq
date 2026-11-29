using Microsoft.UI.Xaml.Media;

namespace Estoq.App.Controls;

/// <summary>
/// The motion of the dashboard's data: when a filter or a date range changes, the figures and shapes glide from what is shown to the new values instead of
/// snapping. Hover pops (<see cref="PopMotion"/>) are 100 ms, the design system's cap for UI motion; these data tweens are allowed up to 150 ms, still fast
/// enough to feel immediate. The data itself is always ready at once (the view model updates first); the motion is purely visual, always starts from what
/// is on screen now, and never blocks input.
/// </summary>
internal static class Motion
{
    /// <summary>Length of a data tween in milliseconds.</summary>
    public const int DataMilliseconds = 150;

    private static int _instantly;

    /// <summary>True when data tweens should run: Windows animations are on and the page is not loading its first values.</summary>
    public static bool Enabled => _instantly == 0 && PopMotion.AnimationsEnabled;

    /// <summary>Runs <paramref name="action"/> with every data tween applied at once, for the values a page shows when it opens (no animation on first load).</summary>
    public static void Instantly(Action action)
    {
        _instantly++;
        try
        {
            action();
        }
        finally
        {
            _instantly--;
        }
    }
}

/// <summary>
/// One data tween: calls a step function with a progress from 0 to 1 over <see cref="Motion.DataMilliseconds"/> ms, ease-out, and always ends with
/// step(1). Starting it again cancels the running one, so the caller restarts from the state currently shown (no queueing). With motion off it just
/// calls step(1). It is driven by the frame clock (<see cref="CompositionTarget.Rendering"/>), so it needs no storyboard or XAML property to animate.
/// </summary>
internal sealed class Tween
{
    private Action<double>? _step;
    private long _startTicks;
    private bool _running;

    public bool IsRunning => _running;

    public void Start(Action<double> step)
    {
        Stop();
        if (!Motion.Enabled)
        {
            step(1);
            return;
        }

        _step = step;
        _startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _running = true;
        CompositionTarget.Rendering += OnFrame;
        step(0);
    }

    /// <summary>Stops the running tween without calling its step again; the caller draws the state it wants.</summary>
    public void Stop()
    {
        if (_running)
        {
            CompositionTarget.Rendering -= OnFrame;
            _running = false;
        }

        _step = null;
    }

    private void OnFrame(object? sender, object e)
    {
        if (_step is not { } step)
        {
            Stop();
            return;
        }

        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(_startTicks).TotalMilliseconds;
        var linear = Math.Min(1, elapsed / Motion.DataMilliseconds);
        if (linear >= 1)
        {
            Stop();
            step(1);
            return;
        }

        step(1 - (1 - linear) * (1 - linear));
    }
}
