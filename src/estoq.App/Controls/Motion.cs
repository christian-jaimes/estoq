using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Estoq.App.Controls;

/// <summary>
/// The motion of the dashboard's data: when a filter or a date range changes, the figures and shapes glide from what is shown to the new values instead of
/// snapping. Hover pops (<see cref="PopMotion"/>) are 100 ms, the design system's cap for UI motion; these data tweens are allowed up to 150 ms, still fast
/// enough to feel immediate. The data itself is always ready at once (the view model updates first); the motion is purely visual, always starts from what
/// is on screen now, and never blocks input.
/// </summary>
internal static class Motion
{
    /// <summary>The standard UI motion (hover pops, the detail card sliding, a dialog changing width): 100 ms, the design system's cap.</summary>
    public const int UiMilliseconds = 100;

    /// <summary>Length of a data tween in milliseconds.</summary>
    public const int DataMilliseconds = 150;

    /// <summary>Sidebar collapse or expand: the width glides over this long; the labels are gone by <see cref="SidebarContentHiddenBy"/>, back at <see cref="SidebarContentShownAt"/>, and the state flips at <see cref="SidebarFlipAt"/>.</summary>
    public const int SidebarMilliseconds = 240;
    public const int SidebarContentHiddenBy = 80;
    public const int SidebarContentShownAt = 140;
    public const int SidebarFlipAt = 110;

    /// <summary>Dimming layer behind a pop-up, fading in and out.</summary>
    public const int PopupOverlayOpenMilliseconds = 200;
    public const int PopupOverlayCloseMilliseconds = 140;

    /// <summary>Sign-in: the password row sliding in or out when switching between code and email.</summary>
    public const int SignInSwapMilliseconds = 230;

    /// <summary>Add product: the remove button of an image thumbnail fading with the pointer.</summary>
    public const int ThumbnailHoverMilliseconds = 80;

    /// <summary>Circular reveal when the theme is switched.</summary>
    public const int ThemeRevealMilliseconds = 450;

    /// <summary>Ease-in-out for moves and fades (the design system's standard curve).</summary>
    public static CubicEase EaseInOut() => new() { EasingMode = EasingMode.EaseInOut };

    /// <summary>Ease-out for entrances.</summary>
    public static CubicEase EaseOut() => new() { EasingMode = EasingMode.EaseOut };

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
