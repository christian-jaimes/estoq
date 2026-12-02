using Microsoft.Extensions.Logging;

namespace Estoq.App.Services;

/// <summary>
/// A screen or form that starts clean after sign-out (docs/technical/ui-implementation.md, "Sign-out reset"): filters, searches, selections,
/// open detail cards and half-filled forms go, and anything sensitive leaves memory. Register each implementation as an <see cref="IScreenReset"/> in App.xaml.cs.
/// </summary>
public interface IScreenReset
{
    void ResetForSignOut();
}

/// <summary>Resets every registered screen when the session ends, whether by Log out, F12 or inactivity.</summary>
public interface ISignOutReset
{
}

public sealed class SignOutResetService : ISignOutReset
{
    private readonly IPopupService _popups;
    private readonly IFeedbackService _feedback;
    private readonly IEnumerable<IScreenReset> _screens;
    private readonly ILogger<SignOutResetService> _logger;

    public SignOutResetService(ISessionService session, IPopupService popups, IFeedbackService feedback, IEnumerable<IScreenReset> screens, ILogger<SignOutResetService> logger)
    {
        _popups = popups;
        _feedback = feedback;
        _screens = screens;
        _logger = logger;
        session.SignedOut += (_, _) => Run();
    }

    private void Run()
    {
        // Pop-ups and dialogs close first, so no screen is reset while a form is still on top of it.
        _popups.Close();
        foreach (var screen in _screens)
        {
            try
            {
                screen.ResetForSignOut();
            }
            catch (Exception ex)
            {
                // One screen failing to reset must not leave the others (or the sign-in screen) stuck behind it.
                _logger.LogError(ex, "Sign-out reset failed for {Screen}", screen.GetType().Name);
            }
        }

        _feedback.Reset();
    }
}
