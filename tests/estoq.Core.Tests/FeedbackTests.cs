using Estoq.Core.Feedback;
using Xunit;

namespace Estoq.Core.Tests;

public class FeedbackTests
{
    private sealed class FakeScheduler : IDelayScheduler
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

        private readonly List<(DateTimeOffset At, Action Run, Handle Handle)> _pending = [];

        public IDisposable Schedule(TimeSpan delay, Action callback)
        {
            var handle = new Handle();
            _pending.Add((Now + delay, callback, handle));
            return handle;
        }

        public void Advance(TimeSpan by)
        {
            var target = Now + by;
            while (true)
            {
                var due = _pending.Where(p => !p.Handle.Cancelled && p.At <= target).OrderBy(p => p.At).Cast<(DateTimeOffset At, Action Run, Handle Handle)?>().FirstOrDefault();
                if (due is null)
                {
                    break;
                }

                _pending.Remove(due.Value);
                Now = due.Value.At;
                due.Value.Run();
            }

            Now = target;
        }

        private sealed class Handle : IDisposable
        {
            public bool Cancelled { get; private set; }

            public void Dispose() => Cancelled = true;
        }
    }

    private static (LoadingGate Gate, FakeScheduler Time) NewGate()
    {
        var time = new FakeScheduler();
        return (new LoadingGate(time, () => time.Now), time);
    }

    [Fact]
    public void FastWorkNeverShowsTheIndicator()
    {
        var (gate, time) = NewGate();
        var changes = 0;
        gate.Changed += (_, _) => changes++;

        using (gate.Begin())
        {
            time.Advance(TimeSpan.FromMilliseconds(399));
            Assert.False(gate.IsVisible);
        }

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(gate.IsVisible);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void SlowWorkShowsTheIndicatorAfterTheDelay()
    {
        var (gate, time) = NewGate();
        var scope = gate.Begin();
        time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.True(gate.IsVisible);
        scope.Dispose();
    }

    [Fact]
    public void ShownIndicatorStaysForTheMinimumTime()
    {
        var (gate, time) = NewGate();
        var scope = gate.Begin();
        time.Advance(TimeSpan.FromMilliseconds(450));
        Assert.True(gate.IsVisible);

        scope.Dispose();
        Assert.True(gate.IsVisible); // shown 50 ms ago: stays up for the rest of the 500 ms
        time.Advance(TimeSpan.FromMilliseconds(449));
        Assert.True(gate.IsVisible);
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(gate.IsVisible);
    }

    [Fact]
    public void IndicatorGoesAtOnceWhenItWasShownLongEnough()
    {
        var (gate, time) = NewGate();
        var scope = gate.Begin();
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.True(gate.IsVisible);
        scope.Dispose();
        Assert.False(gate.IsVisible);
    }

    [Fact]
    public void OverlappingWorkSharesOneIndicator()
    {
        var (gate, time) = NewGate();
        var first = gate.Begin();
        time.Advance(TimeSpan.FromMilliseconds(200));
        var second = gate.Begin();
        time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.True(gate.IsVisible);

        first.Dispose();
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(gate.IsVisible);

        second.Dispose();
        Assert.False(gate.IsVisible);
    }

    [Fact]
    public void DisposingTwiceCountsOnce()
    {
        var (gate, _) = NewGate();
        var first = gate.Begin();
        var second = gate.Begin();
        first.Dispose();
        first.Dispose();
        Assert.True(gate.IsRunning);
        second.Dispose();
        Assert.False(gate.IsRunning);
    }

    [Fact]
    public void ResetHidesAndForgetsRunningWork()
    {
        var (gate, time) = NewGate();
        _ = gate.Begin();
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(gate.IsVisible);

        gate.Reset();
        Assert.False(gate.IsVisible);
        Assert.False(gate.IsRunning);
    }

    [Fact]
    public void SaveGoesIdleSavingSavedAndBackOnEdit()
    {
        var save = new SaveStateMachine();
        Assert.Equal(SaveState.Idle, save.State);
        Assert.True(save.Begin());
        Assert.True(save.IsSaving);
        save.Succeed();
        Assert.True(save.IsSaved);
        save.Edit();
        Assert.Equal(SaveState.Idle, save.State);
    }

    [Fact]
    public void SecondSaveWhileSavingIsRefused()
    {
        var save = new SaveStateMachine();
        Assert.True(save.Begin());
        Assert.False(save.Begin());
    }

    [Fact]
    public void FailedSaveReturnsToIdleAndEditDoesNotInterruptASave()
    {
        var save = new SaveStateMachine();
        save.Begin();
        save.Edit();
        Assert.True(save.IsSaving);
        save.Fail();
        Assert.Equal(SaveState.Idle, save.State);
    }

    [Fact]
    public void SaveRaisesChangedOnlyWhenTheStateChanges()
    {
        var save = new SaveStateMachine();
        var changes = 0;
        save.Changed += (_, _) => changes++;
        save.Edit();
        save.Reset();
        Assert.Equal(0, changes);
        save.Begin();
        save.Succeed();
        Assert.Equal(2, changes);
    }

    [Fact]
    public void ToastsKeepOnlyTheNewestThree()
    {
        var queue = new ToastQueue();
        for (var i = 1; i <= 5; i++)
        {
            queue.Show(ToastKind.Success, $"Saved {i}");
        }

        Assert.Equal(["Saved 3", "Saved 4", "Saved 5"], queue.Items.Select(t => t.Message));
    }

    [Fact]
    public void SameToastAgainRenewsInsteadOfStacking()
    {
        var queue = new ToastQueue();
        var first = queue.Show(ToastKind.Success, "Settings saved");
        queue.Show(ToastKind.Info, "Other");
        var again = queue.Show(ToastKind.Success, "Settings saved");

        Assert.Equal(2, queue.Items.Count);
        Assert.NotEqual(first.Id, again.Id);
        Assert.Equal("Settings saved", queue.Items[^1].Message);
    }

    [Fact]
    public void ErrorsStayLongerThanSuccesses()
    {
        var queue = new ToastQueue();
        Assert.True(queue.Show(ToastKind.Error, "Failed").Duration > queue.Show(ToastKind.Success, "Done").Duration);
    }

    [Fact]
    public void DismissAndClearRemoveToasts()
    {
        var queue = new ToastQueue();
        var one = queue.Show(ToastKind.Success, "One");
        queue.Show(ToastKind.Success, "Two");
        queue.Dismiss(one.Id);
        queue.Dismiss(999);
        Assert.Single(queue.Items);
        queue.Clear();
        Assert.Empty(queue.Items);
    }

    [Fact]
    public void BlankToastMessageIsRejected() =>
        Assert.Throws<ArgumentException>(() => new ToastQueue().Show(ToastKind.Info, " "));
}
