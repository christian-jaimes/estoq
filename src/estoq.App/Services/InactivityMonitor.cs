using Estoq.Core.SignIn;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Services;

/// <summary>Security settings the owner changes in Settings > Store.</summary>
public interface ISecuritySettings
{
    /// <summary>Idle time after which the user is logged out. Always within the allowed range.</summary>
    TimeSpan InactivityTimeout { get; }
}

/// <summary>
/// Reads the inactivity timeout from the store settings. The monitor asks every second, so the value is kept for a few seconds before the file is read again;
/// a change in Settings therefore takes effect within moments.
/// </summary>
public sealed class SecuritySettings : ISecuritySettings
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);

    private readonly IStoreSettingsTable _table;
    private TimeSpan _timeout = InactivityPolicy.DefaultTimeout;
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    public SecuritySettings(IStoreSettingsTable table) => _table = table;

    public TimeSpan InactivityTimeout
    {
        get
        {
            if (DateTimeOffset.UtcNow - _readAt >= CacheFor)
            {
                _timeout = double.TryParse(_table.Value(StoreKeys.InactivityMinutes), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var minutes)
                    ? InactivityPolicy.Clamp(TimeSpan.FromMinutes(minutes))
                    : InactivityPolicy.DefaultTimeout;
                _readAt = DateTimeOffset.UtcNow;
            }

            return _timeout;
        }
    }
}

/// <summary>Logs the user out once there has been no pointer or keyboard input for the inactivity timeout.</summary>
public interface IInactivityMonitor
{
    /// <summary>Starts watching input on <paramref name="root"/>. Called once by the main window.</summary>
    void Attach(UIElement root, DispatcherQueue dispatcher);
}

public sealed class InactivityMonitor : IInactivityMonitor
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    private readonly ISessionService _session;
    private readonly ISecuritySettings _settings;
    private DateTimeOffset _lastActivity = DateTimeOffset.UtcNow;
    private DateTimeOffset _lastPointer;
    private DispatcherQueueTimer? _timer; // referenced so it is not collected

    public InactivityMonitor(ISessionService session, ISecuritySettings settings)
    {
        _session = session;
        _settings = settings;
        _session.SignedIn += (_, _) => Touch();
    }

    public void Attach(UIElement root, DispatcherQueue dispatcher)
    {
        // handledEventsToo: controls mark most input handled, and that is still activity.
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Touch()), true);
        root.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => Touch()), true);
        root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, _) => Touch()), true);
        root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnPointerMoved), true);

        var timer = _timer = dispatcher.CreateTimer();
        timer.Interval = CheckInterval;
        timer.IsRepeating = true;
        timer.Tick += (_, _) => Check();
        timer.Start();
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        // Moves fire many times a second; once a second is enough.
        var now = DateTimeOffset.UtcNow;
        if (now - _lastPointer >= CheckInterval)
        {
            _lastPointer = now;
            Touch();
        }
    }

    private void Touch() => _lastActivity = DateTimeOffset.UtcNow;

    private void Check()
    {
        if (_session.IsSignedIn && InactivityPolicy.HasExpired(_lastActivity, DateTimeOffset.UtcNow, _settings.InactivityTimeout))
        {
            _session.SignOut(SignOutReason.Inactivity);
        }
    }
}
