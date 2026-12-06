namespace Estoq.Infrastructure.Backup;

/// <summary>The step a restore is on, for the text under the progress bar.</summary>
public enum RestoreStage
{
    Preparing,
    Downloading,
    Checking,
    Securing,
    SafetyCopy,
    Finishing,
}

/// <summary>The step a backup run is on, for the text in the backing-up pop-up.</summary>
public enum BackupStage
{
    Copying,
    Encrypting,
    Checking,
    Saving,
    Uploading,
}

/// <summary>How far a restore is: its step and the overall progress, 0 to 1.</summary>
public readonly record struct RestoreProgress(RestoreStage Stage, double Fraction);

/// <summary>Reports on the calling thread, at once (unlike <see cref="Progress{T}"/>, which posts), so reports stay in order.</summary>
internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

/// <summary>
/// Runs a step that cannot say how far along it is (an integrity check, a rekey). The bar creeps towards the end of its range at the pace a step of this
/// size usually takes, instead of standing still, and jumps to the end when the step finishes.
/// </summary>
internal static class SlowStep
{
    public static T Run<T>(Func<T> work, double from, double to, double expectedSeconds, Action<double> report)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var done = false;
        var gate = new object();
        using var timer = new Timer(
            _ =>
            {
                lock (gate)
                {
                    if (!done)
                    {
                        report(from + ((to - from) * 0.95 * (1 - Math.Exp(-started.Elapsed.TotalSeconds / expectedSeconds))));
                    }
                }
            },
            null,
            250,
            250);
        try
        {
            var result = work();
            lock (gate)
            {
                done = true;
                report(to);
            }

            return result;
        }
        finally
        {
            lock (gate)
            {
                done = true;
            }
        }
    }
}
