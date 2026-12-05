using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Estoq.Core.Feedback;
using Microsoft.UI.Dispatching;

namespace Estoq.App.Services;

/// <summary>One toast on screen. Records compare by value, so <see cref="CollectionSync"/> only touches toasts that came or went.</summary>
public sealed record ToastItem(long Id, ToastKind Kind, string Message)
{
    public bool IsSuccess => Kind == ToastKind.Success;

    public bool IsInfo => Kind == ToastKind.Info;

    public bool IsWarning => Kind == ToastKind.Warning;

    public bool IsError => Kind == ToastKind.Error;
}

/// <summary>
/// Shared feedback for long and finished work (docs/technical/ui-implementation.md, "Loading states" and "Toasts"): a busy pill that only
/// appears when work takes longer than a moment, and short toasts that confirm a save.
/// </summary>
public interface IFeedbackService : System.ComponentModel.INotifyPropertyChanged
{
    ObservableCollection<ToastItem> Toasts { get; }

    /// <summary>True while the busy pill shows: some work has run longer than the loading delay.</summary>
    bool IsBusyVisible { get; }

    /// <summary>What the busy pill says, for the most recently started work ("Exporting...").</summary>
    string BusyText { get; }

    void Show(ToastKind kind, string message);

    void Dismiss(long id);

    /// <summary>Runs <paramref name="work"/>; the busy pill appears only if it is still running after the loading delay.</summary>
    Task RunAsync(string busyText, Func<Task> work);

    Task<T> RunAsync<T>(string busyText, Func<Task<T>> work);

    /// <summary>
    /// Like <see cref="RunAsync{T}"/> for work that knows how far along it is: the busy pill shows a progress bar and a percentage instead of the spinner.
    /// The work reports a fraction from 0 to 1; reports arrive on the UI thread.
    /// </summary>
    Task<T> RunWithProgressAsync<T>(string busyText, Func<IProgress<double>, Task<T>> work);

    /// <summary>True while the busy pill shows a progress bar (<see cref="Progress"/>) in place of the spinner.</summary>
    bool HasProgress { get; }

    /// <summary>Progress of the running work, 0 to 100.</summary>
    double Progress { get; }

    /// <summary>Progress as text, for example "42 %".</summary>
    string ProgressText { get; }

    /// <summary>A loading gate on the shared timer, for a control that shows its own spinner (a button) instead of the busy pill.</summary>
    LoadingGate CreateGate();

    /// <summary>Clears every toast and the busy pill (sign-out).</summary>
    void Reset();
}

/// <summary>Calls back on the UI thread after a delay. Created on the UI thread (the main window resolves it).</summary>
public sealed class DispatcherDelayScheduler : IDelayScheduler
{
    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();

    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        var timer = _queue.CreateTimer();
        timer.Interval = delay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            callback();
        };
        timer.Start();
        return new Handle(timer);
    }

    private sealed class Handle(DispatcherQueueTimer timer) : IDisposable
    {
        public void Dispose() => timer.Stop();
    }
}

public sealed partial class FeedbackService : ObservableObject, IFeedbackService
{
    private readonly IDelayScheduler _scheduler;
    private readonly LoadingGate _gate;
    private readonly ToastQueue _queue = new();
    private readonly Dictionary<long, IDisposable> _timers = [];

    public FeedbackService()
    {
        _scheduler = new DispatcherDelayScheduler();
        _gate = new LoadingGate(_scheduler, () => DateTimeOffset.UtcNow);
        _gate.Changed += (_, _) => OnPropertyChanged(nameof(IsBusyVisible));
        _queue.Changed += (_, _) => SyncToasts();
    }

    public ObservableCollection<ToastItem> Toasts { get; } = [];

    public bool IsBusyVisible => _gate.IsVisible;

    [ObservableProperty]
    public partial string BusyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasProgress { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    public string ProgressText => Progress.ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " %";

    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(ProgressText));

    public void Show(ToastKind kind, string message)
    {
        var toast = _queue.Show(kind, message);
        _timers[toast.Id] = _scheduler.Schedule(toast.Duration, () => Dismiss(toast.Id));
    }

    public void Dismiss(long id) => _queue.Dismiss(id);

    public async Task RunAsync(string busyText, Func<Task> work)
    {
        BusyText = busyText;
        using (_gate.Begin())
        {
            await work();
        }
    }

    public async Task<T> RunAsync<T>(string busyText, Func<Task<T>> work)
    {
        BusyText = busyText;
        using (_gate.Begin())
        {
            return await work();
        }
    }

    public async Task<T> RunWithProgressAsync<T>(string busyText, Func<IProgress<double>, Task<T>> work)
    {
        BusyText = busyText;
        Progress = 0;
        HasProgress = true;

        // Created here, on the UI thread, so every report lands on it.
        var report = new Progress<double>(fraction => Progress = Math.Clamp(fraction, 0d, 1d) * 100);
        try
        {
            using (_gate.Begin())
            {
                return await work(report);
            }
        }
        finally
        {
            HasProgress = false;
        }
    }

    public LoadingGate CreateGate() => new(_scheduler, () => DateTimeOffset.UtcNow);

    public void Reset()
    {
        _gate.Reset();
        HasProgress = false;
        _queue.Clear();
    }

    private void SyncToasts()
    {
        // Timers of toasts that are gone (dismissed, pushed out by newer ones, or renewed) stop with them.
        var live = _queue.Items.Select(t => t.Id).ToHashSet();
        foreach (var id in _timers.Keys.Where(id => !live.Contains(id)).ToList())
        {
            _timers[id].Dispose();
            _timers.Remove(id);
        }

        Toasts.SyncWith(_queue.Items.Select(t => new ToastItem(t.Id, t.Kind, t.Message)));
    }
}

/// <summary>Short calls for view models: <c>UserFeedback.Success("Toast_SettingsSaved")</c>. Texts come from Strings.resx (EN + ES).</summary>
public static class UserFeedback
{
    private static IFeedbackService Service => AppServices.Get<IFeedbackService>();

    // Every toast is also written to the notification log (the bell), so it can be read later. A toast about a record can carry a target:
    // clicking its notification opens that record. The detail line is a built text (a receipt number, a product name).
    public static void Success(string textKey, NotificationTarget? target = null, string detail = "") => Raise(ToastKind.Success, textKey, string.Empty, detail, target);

    public static void Info(string textKey, NotificationTarget? target = null, string detail = "") => Raise(ToastKind.Info, textKey, string.Empty, detail, target);

    public static void Error(string textKey, string detail = "") => Raise(ToastKind.Error, textKey, string.Empty, detail, null);

    /// <summary>A toast with text that is already built (it carries a number, a file name or an error).</summary>
    public static void Show(ToastKind kind, string message, NotificationTarget? target = null) => Raise(kind, string.Empty, message, string.Empty, target);

    private static void Raise(ToastKind kind, string textKey, string builtText, string detail, NotificationTarget? target)
    {
        Service.Show(kind, builtText.Length > 0 ? builtText : Loc.Get(textKey));
        AppServices.Get<INotificationService>().Add(new AppNotification(
            Guid.NewGuid().ToString("N")[..12],
            NotificationKind.Activity,
            [textKey, builtText],
            detail.Length > 0 ? [detail] : [],
            DateTimeOffset.Now,
            false,
            target,
            kind));
    }

    /// <summary>Runs long work behind the busy pill; <paramref name="busyTextKey"/> is a Strings.resx key such as "Busy_Exporting".</summary>
    public static Task RunAsync(string busyTextKey, Func<Task> work) => Service.RunAsync(Loc.Get(busyTextKey), work);

    public static Task<T> RunAsync<T>(string busyTextKey, Func<Task<T>> work) => Service.RunAsync(Loc.Get(busyTextKey), work);

    /// <summary>Long work that reports progress (0 to 1): the busy pill shows a progress bar.</summary>
    public static Task<T> RunWithProgressAsync<T>(string busyTextKey, Func<IProgress<double>, Task<T>> work) => Service.RunWithProgressAsync(Loc.Get(busyTextKey), work);
}
