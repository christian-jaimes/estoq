using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.SignIn;
using Microsoft.UI.Dispatching;

namespace Estoq.App.ViewModels;

/// <summary>
/// Sign-in screen (docs/features/sign-in.md). A six-digit code signs in directly; typing a letter switches to email
/// and password. Failures are generic. After five wrong attempts the screen locks and counts down.
/// </summary>
public sealed partial class SignInViewModel : ObservableObject
{
    private readonly IAccountService _accounts;
    private readonly ISessionService _session;
    private readonly ILocalizer _localizer;
    private readonly IUserPreferenceSync _preferences;
    private readonly Estoq.Core.Feedback.LoadingGate _checkGate;
    private DispatcherQueueTimer? _lockTimer;
    private bool _isNormalizing;
    private int? _previewedFor;
    private ThemePreference? _themeBeforePreview;

    public SignInViewModel(IAccountService accounts, ISessionService session, ILocalizer localizer, IUserPreferenceSync preferences, IFeedbackService feedback)
    {
        // The Sign in button shows a spinner only when the credential check outlasts the loading delay (ui-implementation.md, "Loading states").
        _checkGate = feedback.CreateGate();
        _checkGate.Changed += (_, _) => IsChecking = _checkGate.IsVisible;
        _accounts = accounts;
        _session = session;
        _localizer = localizer;
        _preferences = preferences;

        if (_session.LastSignOutReason == SignOutReason.Inactivity)
        {
            ShowNotice(_localizer["SignIn_InactivityNotice"]);
        }

        _session.ClearSignOutReason();
        ResumeLockIfAny();
        WarmUp();
    }

    /// <summary>
    /// Runs the first database lookups and the password hash once in the background while the form is shown, so the real check on submit is fast
    /// (the first call otherwise pays for query compilation and JIT, which made the skeleton appear late).
    /// </summary>
    private void WarmUp() => _ = Task.Run(() =>
    {
        try
        {
            _accounts.FindStaffId("000000");
            _accounts.FindStaffId("warm@up.local");
            PasswordHasher.Hash("warm-up");
        }
        catch
        {
            // Warming is best effort; the real sign-in reports any problem.
        }
    });

    /// <summary>Raised after a successful sign-in; the page then opens the shell.</summary>
    public event EventHandler? SignedIn;

    /// <summary>Requests field feedback before the failed credentials are cleared.</summary>
    public event Action<bool>? FailureAnimationRequested;

    [ObservableProperty]
    public partial string Identifier { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPasswordRevealed { get; set; }

    /// <summary>Calm message under the fields: a failure, a lock countdown or the inactivity notice.</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsMessageError { get; set; }

    [ObservableProperty]
    public partial bool IsLocked { get; set; }

    public bool IsEmailMode => SignInRules.Classify(Identifier) == IdentifierKind.Email;

    public bool IsCodeMode => !IsEmailMode;

    public string Subtitle => _localizer[IsEmailMode ? "SignIn_SubtitlePassword" : "SignIn_SubtitleCode"];

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    /// <summary>Eye icon: shows the password, or crosses it out while it is visible.</summary>
    public string RevealGlyph => IsPasswordRevealed ? "" : "";

    public string RevealToolTip => _localizer[IsPasswordRevealed ? "SignIn_HidePassword" : "SignIn_ShowPassword"];

    public bool IsNotLocked => !IsLocked;

    /// <summary>True while the credential check is still running after the loading delay; the button then shows a spinner.</summary>
    [ObservableProperty]
    public partial bool IsChecking { get; set; }

    public bool IsNotChecking => !IsChecking;

    partial void OnIsCheckingChanged(bool value) => OnPropertyChanged(nameof(IsNotChecking));

    partial void OnIdentifierChanged(string value)
    {
        if (_isNormalizing)
        {
            return;
        }

        // Digits are capped at six; anything else is kept as typed.
        var normalized = SignInRules.Normalize(value);
        if (normalized != value)
        {
            _isNormalizing = true;
            Identifier = normalized;
            _isNormalizing = false;
        }

        OnPropertyChanged(nameof(IsEmailMode));
        OnPropertyChanged(nameof(IsCodeMode));
        OnPropertyChanged(nameof(Subtitle));
        if (!IsLocked)
        {
            ClearMessage();
        }

        if (!IsEmailMode)
        {
            Password = string.Empty;
        }

        // While the email is typed the person's own theme is shown, so the shell and the skeleton are already in it when they press Enter.
        // Typing animates the switch with the same circular reveal as the theme toggle; submitting never does.
        PreviewThemeFor(IsEmailMode ? Identifier : string.Empty, animate: true);

        // A complete code signs in on its own.
        if (SignInRules.IsCompleteCode(Identifier))
        {
            SubmitCommand.Execute(null);
        }
    }

    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(HasMessage));

    partial void OnIsLockedChanged(bool value) => OnPropertyChanged(nameof(IsNotLocked));

    partial void OnIsPasswordRevealedChanged(bool value)
    {
        OnPropertyChanged(nameof(RevealGlyph));
        OnPropertyChanged(nameof(RevealToolTip));
    }

    [RelayCommand]
    private void TogglePasswordReveal() => IsPasswordRevealed = !IsPasswordRevealed;

    /// <summary>Set by the page: shows the skeleton and returns once it is painted, so it is on screen before the sign-in work blocks the window.</summary>
    public Func<Task>? BeforeSignIn { get; set; }

    private bool _isSigningIn;

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (IsLocked || _isSigningIn)
        {
            return;
        }

        if (!SignInRules.CanSubmit(Identifier, Password))
        {
            ShowError(_localizer["SignIn_Incomplete"]);
            FailureAnimationRequested?.Invoke(IsEmailMode);
            return;
        }

        var identifier = Identifier;
        var password = IsEmailMode ? Password : null;
        _isSigningIn = true;
        try
        {
            // The credentials are checked before anything animates: a failure only shows the field error state.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            SignInResult result;
            using (_checkGate.Begin())
            {
                result = await Task.Run(() => _accounts.SignIn(identifier, password));
            }

            System.Diagnostics.Debug.WriteLine($"[signin] check {watch.ElapsedMilliseconds} ms");

            if (result.Outcome != SignInOutcome.Success || result.User is not { } user)
            {
                HandleFailure(result.Outcome == SignInOutcome.LockedOut);
                return;
            }

            // Success: the skeleton is painted first so it is on screen before the sign-in work below blocks the window.
            // A code signs in on the sixth digit, so its theme was not known earlier. The reveal grows from the sign-in form to the skeleton, which is built
            // behind the old picture already in the new theme. It animates on the compositor, so it keeps playing while the work below blocks the UI thread.
            var paint = BeforeSignIn ?? (() => Task.CompletedTask);
            var painted = false;
            if (user.StaffId != _previewedFor)
            {
                if (_themeBeforePreview is { } before)
                {
                    _preferences.RestoreTheme(before);
                    _themeBeforePreview = null;
                }

                _previewedFor = user.StaffId;
                _themeBeforePreview = await _preferences.PreviewThemeBehindAsync(user.StaffId, paint);
                painted = true;
            }

            if (!painted)
            {
                await _preferences.CoverBehindAsync(paint);
            }

            CompleteSignIn(user, watch);
        }
        finally
        {
            _isSigningIn = false;
        }
    }

    private void CompleteSignIn(SessionUser user, System.Diagnostics.Stopwatch watch)
    {
        ClearMessage();
        Password = string.Empty;
        _previewedFor = null;
        _themeBeforePreview = null;

        // This person's own theme, language and glass look come back before the shell opens.
        _preferences.Apply(user.StaffId);
        System.Diagnostics.Debug.WriteLine($"[signin] preferences applied at {watch.ElapsedMilliseconds} ms");
        _session.SignIn(user);
        System.Diagnostics.Debug.WriteLine($"[signin] session started at {watch.ElapsedMilliseconds} ms");
        SignedIn?.Invoke(this, EventArgs.Empty);
    }

    private void HandleFailure(bool lockedOut)
    {
        PreviewThemeFor(string.Empty);
        FailureAnimationRequested?.Invoke(IsEmailMode);
        ResetInputAfterFailure();
        if (lockedOut)
        {
            StartLock();
        }
        else
        {
            ShowError(_localizer["SignIn_Failed"]);
        }
    }

    /// <summary>
    /// Shows the theme of the person this code or email belongs to, and puts the previous theme back when it belongs to nobody (or the input is cleared).
    /// The lookup reads the cached staff table only; it never touches the lockout.
    /// </summary>
    private void PreviewThemeFor(string identifier, bool animate = false)
    {
        var id = SignInRules.CanSubmit(identifier, "x") ? _accounts.FindStaffId(identifier) : null;
        if (id == _previewedFor)
        {
            return;
        }

        if (_themeBeforePreview is { } before)
        {
            _preferences.RestoreTheme(before, animate);
            _themeBeforePreview = null;
        }

        _previewedFor = id;
        if (id is { } staff)
        {
            _themeBeforePreview = _preferences.PreviewTheme(staff, animate);
        }
    }

    /// <summary>A wrong password is cleared; a wrong code is cleared too, so it can be typed again straight away.</summary>
    private void ResetInputAfterFailure()
    {
        Password = string.Empty;
        if (IsCodeMode)
        {
            Identifier = string.Empty;
        }
    }

    /// <summary>Stops the countdown timer when the page goes away.</summary>
    public void Stop()
    {
        _lockTimer?.Stop();
        _lockTimer = null;
    }

    private void ResumeLockIfAny()
    {
        if (_accounts.LockRemaining > TimeSpan.Zero)
        {
            StartLock();
        }
    }

    private void StartLock()
    {
        IsLocked = true;
        UpdateLockMessage();
        _lockTimer ??= CreateTimer();
        _lockTimer?.Start();
    }

    private DispatcherQueueTimer? CreateTimer()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            return null;
        }

        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.IsRepeating = true;
        timer.Tick += (_, _) => UpdateLockMessage();
        return timer;
    }

    private void UpdateLockMessage()
    {
        var remaining = _accounts.LockRemaining;
        if (remaining <= TimeSpan.Zero)
        {
            _lockTimer?.Stop();
            IsLocked = false;
            ClearMessage();
            return;
        }

        // Round up so the countdown never shows 0:00 while still locked.
        var shown = TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds));
        ShowError(_localizer.Format("SignIn_Locked", shown.ToString(@"m\:ss", _localizer.Culture)));
    }

    private void ShowError(string text)
    {
        IsMessageError = true;
        Message = text;
    }

    private void ShowNotice(string text)
    {
        IsMessageError = false;
        Message = text;
    }

    private void ClearMessage() => Message = string.Empty;
}
