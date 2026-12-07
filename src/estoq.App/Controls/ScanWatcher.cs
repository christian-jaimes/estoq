using Estoq.Core.Scanning;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace Estoq.App.Controls;

/// <summary>
/// Makes a text box understand a barcode scanner. Scanners type the code like a keyboard, fast (see <see cref="ScanDetector"/>), so the search can
/// run as soon as the last character arrives instead of waiting for Enter: a scan ends with the Enter or Tab the scanner sends, or, for scanners
/// that send nothing, after a short pause. Used by <see cref="SearchLookup"/> and by plain search boxes; one place for the timing and the
/// suffix handling.
/// </summary>
public sealed class ScanWatcher
{
    private readonly TextBox _input;
    private readonly Action<string> _onScan;
    private readonly ScanDetector _detector = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _idleTimer;
    private long _submittedAt = long.MinValue;

    public ScanWatcher(TextBox input, Action<string> onScan)
    {
        _input = input;
        _onScan = onScan;
        _idleTimer = input.DispatcherQueue.CreateTimer();
        _idleTimer.IsRepeating = false;
        _idleTimer.Interval = TimeSpan.FromMilliseconds(ScanDetector.IdleMilliseconds);
        _idleTimer.Tick += (_, _) => Submit();
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Enter or VirtualKey.Tab && HandleSuffix())
            {
                e.Handled = true;
            }
        };
    }

    /// <summary>True while the text so far looks like a scan in progress (a fast burst), so hosts can hold back work until the scan is submitted.</summary>
    public bool IsScanInProgress => _detector.LooksLikeScan(_input.Text);

    /// <summary>Call on every change the user makes to the text.</summary>
    public void TextChanged()
    {
        _detector.Changed(Environment.TickCount64, _input.Text);
        if (_detector.LooksLikeScan(_input.Text))
        {
            _idleTimer.Start();
        }
        else
        {
            _idleTimer.Stop();
        }
    }

    /// <summary>Call when the host sets or clears the text itself.</summary>
    public void Reset()
    {
        _idleTimer.Stop();
        _detector.Reset();
    }

    /// <summary>
    /// The Enter or Tab a scanner sends after the code finishes the scan at once. When the idle timer was quicker, the suffix is swallowed
    /// instead, so the code is not submitted twice and Tab does not move focus away from the field.
    /// </summary>
    private bool HandleSuffix()
    {
        if (_detector.LooksLikeScan(_input.Text))
        {
            Submit();
            return true;
        }

        return Environment.TickCount64 - _submittedAt < 250;
    }

    private void Submit()
    {
        _idleTimer.Stop();
        var code = _input.Text.Trim();
        if (code.Length == 0 || !_detector.LooksLikeScan(_input.Text))
        {
            return;
        }

        _detector.Reset();
        _submittedAt = Environment.TickCount64;
        _onScan(code);
    }
}
