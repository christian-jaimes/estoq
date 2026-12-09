using Estoq.App.Services;
using Estoq.App.Views;
using Estoq.App.Views.Setup;
using Estoq.App.Views.SignIn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace Estoq.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = "estoq";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 900));
        // The app always fills the screen's work area (above the taskbar) and cannot be moved, resized or maximized.
        KeepMaximized();
        AppWindow.Changed += OnAppWindowChanged;

        // Closing the window goes to the system tray unless the owner turned that off in Store settings (docs/features/app-shell.md, "Window").
        AppWindow.Closing += OnAppWindowClosing;
        Closed += (_, _) => _tray?.Dispose();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        // Use the initialized window content as the root. This also avoids a null generated
        // x:Name field when Visual Studio launches with stale XAML design-time artifacts.
        var root = Content as FrameworkElement
            ?? throw new InvalidOperationException("MainWindow XAML did not create its root content.");

        // Like Root, resolve the named child from the live XAML tree as well as the generated field.
        // This keeps startup working if Visual Studio has stale generated name fields after a XAML edit.
        HostFrame ??= root.FindName("HostFrame") as Frame ?? FindVisualDescendant<Frame>(root)
            ?? throw new InvalidOperationException("MainWindow XAML did not create its host frame.");

        var minimize = root.FindName("MinimizeButton") as Button
            ?? throw new InvalidOperationException("MainWindow XAML did not create its minimize button.");
        var minimizeLabel = AppServices.Get<ILocalizer>()["Window_Minimize"];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(minimize, minimizeLabel);
        ToolTipService.SetToolTip(minimize, minimizeLabel);
        minimize.Click += (_, _) => ShowWindow(Handle, SwMinimize);
        minimize.LayoutUpdated += (_, _) => PlaceMinimizeButton(root, minimize);

        AppServices.Get<IThemeService>().Attach(root);
        AppServices.Get<IThemeService>().Changed += (_, _) => UpdateCaptionButtons();
        UpdateCaptionButtons();

        // Logging out, by choice or by inactivity, resets every screen (filters, searches, selections, pop-ups) and lands on the sign-in screen.
        // Created first so its SignedOut handler runs before the one below.
        _ = AppServices.Get<ISignOutReset>();
        AppServices.Get<IInactivityMonitor>().Attach(root, DispatcherQueue);
        AppServices.Get<ISessionService>().SignedOut += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            AppServices.Get<IPopupService>().Close();
            ShowSignIn();
        });
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _splashTimer;
    private TrayIcon? _tray;
    private bool _exiting;
    private bool _keepingMaximized;

    private IntPtr Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    /// <summary>
    /// Makes the window fill the screen's work area (everything except the taskbar) and takes away the system minimize and maximize buttons and resizing
    /// (only close stays; minimize is <c>MinimizeButton</c>). A real maximized state is not used: without a maximize box Windows maximizes over the taskbar.
    /// </summary>
    private void KeepMaximized()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter || _keepingMaximized)
        {
            return;
        }

        _keepingMaximized = true;
        try
        {
            if (presenter.State == OverlappedPresenterState.Maximized)
            {
                _ = ShowWindow(Handle, SwRestore);
            }

            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;

            // The window rectangle includes Windows' invisible resize borders (about 8 px each side), which would show as a gap. Measure them and
            // grow the target by the same amount so the visible window touches the edges of the work area.
            var (left, top, right, bottom) = InvisibleBorders();
            var target = new Windows.Graphics.RectInt32(area.X - left, area.Y - top, area.Width + left + right, area.Height + top + bottom);
            if (AppWindow.Position.X != target.X || AppWindow.Position.Y != target.Y || AppWindow.Size.Width != target.Width || AppWindow.Size.Height != target.Height)
            {
                AppWindow.MoveAndResize(target);
            }
        }
        finally
        {
            _keepingMaximized = false;
        }
    }

    /// <summary>The widths of the invisible frame around the window (window rectangle minus the visible frame), in pixels.</summary>
    private (int Left, int Top, int Right, int Bottom) InvisibleBorders()
    {
        const int ExtendedFrameBounds = 9; // DWMWA_EXTENDED_FRAME_BOUNDS
        var window = Handle;
        if (!GetWindowRect(window, out var outer) || DwmGetWindowAttribute(window, ExtendedFrameBounds, out var visible, System.Runtime.InteropServices.Marshal.SizeOf<NativeRect>()) != 0)
        {
            return (0, 0, 0, 0);
        }

        return (Math.Max(0, visible.Left - outer.Left), Math.Max(0, visible.Top - outer.Top), Math.Max(0, outer.Right - visible.Right), Math.Max(0, outer.Bottom - visible.Bottom));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect value, int size);

    private Windows.Graphics.RectInt32 _minimizeRegion;

    private const int SwMaximize = 3;
    private const int SwMinimize = 6;
    private const int SwRestore = 9;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    /// <summary>Puts the minimize button beside the system close button and tells Windows it is clickable although it sits over the drag strip.</summary>
    private void PlaceMinimizeButton(FrameworkElement root, Button minimize)
    {
        var scale = root.XamlRoot?.RasterizationScale ?? 1.0;
        minimize.Margin = new Thickness(0, 0, AppWindow.TitleBar.RightInset / scale, 0);
        if (minimize.ActualWidth <= 0)
        {
            return;
        }

        var bounds = minimize.TransformToVisual(root).TransformBounds(new Windows.Foundation.Rect(0, 0, minimize.ActualWidth, minimize.ActualHeight));
        var region = new Windows.Graphics.RectInt32((int)(bounds.X * scale), (int)(bounds.Y * scale), (int)(bounds.Width * scale), (int)(bounds.Height * scale));
        if (region.Equals(_minimizeRegion))
        {
            return;
        }

        _minimizeRegion = region;
        Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Passthrough, [region]);
    }

    /// <summary>Safety net: if anything moves, resizes or maximizes the visible window, it is fitted to the work area again.</summary>
    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if ((args.DidPresenterChange || args.DidSizeChange || args.DidPositionChange) && sender.IsVisible
            && sender.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Minimized })
        {
            KeepMaximized();
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting || !ShouldCloseToTray())
        {
            return;
        }

        args.Cancel = true;
        HideToTray();
    }

    /// <summary>Close to tray applies once setup is complete and the owner has not turned it off. If the setting cannot be read, closing exits.</summary>
    private static bool ShouldCloseToTray()
    {
        try
        {
            return AppServices.Get<ISetupService>().IsSetupComplete && AppServices.Get<ISettingsService>().CloseToTray;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Hides the window (and its taskbar button) and shows the tray icon. The app keeps running: the backup and catalog schedules go on, and automatic log out
    /// still counts idle time, so a window left in the tray signs out by itself.
    /// </summary>
    private void HideToTray()
    {
        _tray ??= new TrayIcon(Handle, TrayLabels, BringToFront, () => DispatcherQueue.TryEnqueue(Exit));
        _tray.Show();
        AppWindow.Hide();
    }

    private static (string Open, string Exit) TrayLabels()
    {
        var localizer = AppServices.Get<ILocalizer>();
        return (localizer["Tray_Open"], localizer["Tray_Exit"]);
    }

    /// <summary>Shows the window again and puts it in front: from the tray icon, or when a second launch is redirected here.</summary>
    public void BringToFront()
    {
        _tray?.Hide();
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
        {
            _ = ShowWindow(Handle, SwRestore);
        }

        KeepMaximized();
        Activate();
        TrayIcon.BringToForeground(Handle);
    }

    /// <summary>Really closes the app (tray Exit), whatever the close-to-tray setting says.</summary>
    public void Exit()
    {
        _exiting = true;
        _tray?.Dispose();
        Close();
    }

    /// <summary>The time the splash stays on screen.</summary>
    private static readonly TimeSpan SplashDuration = TimeSpan.FromSeconds(2);

    private static T? FindVisualDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            if (FindVisualDescendant<T>(child) is { } nested) return nested;
        }

        return null;
    }

    /// <summary>Shows the splash, then runs <paramref name="next"/> after two seconds.</summary>
    public void ShowSplash(Action next)
    {
        HostFrame.Navigate(typeof(SplashPage), null, new SuppressNavigationTransitionInfo());
        if (HostFrame.Content is SplashPage splash)
        {
            // The whole splash is draggable; there is nothing to click.
            SetTitleBar(splash);
        }

        // Kept in a field: a timer nobody references can be collected before it fires, which left the app on the splash.
        var timer = _splashTimer = DispatcherQueue.CreateTimer();
        timer.Interval = SplashDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => next();
        timer.Start();
    }

    /// <summary>Shows the app shell. <paramref name="crossFade"/> is false when the page is only rebuilt in place (language change).</summary>
    public void ShowShell(bool crossFade = true) => Transition(() =>
    {
        HostFrame.Navigate(typeof(ShellPage), null, new SuppressNavigationTransitionInfo());
        HostFrame.BackStack.Clear();
        if (HostFrame.Content is ShellPage shell)
        {
            SetTitleBar(shell.TitleBarDragRegion);
        }
    }, crossFade, QuickFadeMilliseconds);

    /// <summary>Shows the sign-in screen full window.</summary>
    public void ShowSignIn() => Transition(() =>
    {
        HostFrame.Navigate(typeof(SignInPage), null, new SuppressNavigationTransitionInfo());
        HostFrame.BackStack.Clear();
        if (HostFrame.Content is SignInPage signIn)
        {
            SetTitleBar(signIn.TitleBarDragRegion);
        }
    }, true, HostFrame.Content is SplashPage ? SplashFadeMilliseconds : QuickFadeMilliseconds);

    /// <summary>Shows the first-run wizard full window. Also used to rebuild it after a language change (no cross-fade).</summary>
    public void ShowSetup(bool crossFade = true) => Transition(() =>
    {
        HostFrame.Navigate(typeof(SetupWizardPage), null, new SuppressNavigationTransitionInfo());
        HostFrame.BackStack.Clear();
        if (HostFrame.Content is SetupWizardPage wizard)
        {
            SetTitleBar(wizard.TitleBarDragRegion);
        }
    }, crossFade);

    /// <summary>Fade between sign-in and the app, which people repeat often, so it stays quick.</summary>
    private const int QuickFadeMilliseconds = 150;

    /// <summary>Fade from the splash into sign-in, a one-off that can be gentler.</summary>
    private const int SplashFadeMilliseconds = 300;

    private bool _isTransitioning;

    /// <summary>
    /// Swaps the page with a soft cross-fade: a picture of the old screen is laid over the window, the page changes
    /// underneath, and the picture fades away over <paramref name="fadeMilliseconds"/>. With animations off, while another fade runs, or on any
    /// failure the page just changes.
    /// </summary>
    private async void Transition(Action swap, bool crossFade, int fadeMilliseconds = SplashFadeMilliseconds)
    {
        if (!crossFade || _isTransitioning || Content is not Grid host || HostFrame.Content is null
            || host.ActualWidth <= 0 || !AppWindow.IsVisible || !new UISettings().AnimationsEnabled)
        {
            swap();
            return;
        }

        _isTransitioning = true;
        Image? snapshot = null;
        var swapped = false;
        try
        {
            snapshot = await ScreenSnapshot.CaptureAsync(HostFrame);
            host.Children.Add(snapshot);
            swapped = true;
            swap();
            await ScreenSnapshot.NextFrameAsync();

            var fade = new DoubleAnimation
            {
                From = 1,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(fadeMilliseconds),
                EasingFunction = Estoq.App.Controls.Motion.EaseInOut(),
            };
            Storyboard.SetTarget(fade, snapshot);
            Storyboard.SetTargetProperty(fade, "Opacity");
            var storyboard = new Storyboard();
            storyboard.Children.Add(fade);
            var shown = snapshot;
            storyboard.Completed += (_, _) =>
            {
                host.Children.Remove(shown);
                _isTransitioning = false;
            };
            storyboard.Begin();
        }
        catch
        {
            if (snapshot is not null)
            {
                host.Children.Remove(snapshot);
            }

            if (!swapped)
            {
                swap();
            }

            _isTransitioning = false;
        }
    }

    private void UpdateCaptionButtons()
    {
        // Caption glyphs follow the app theme, not the Windows theme.
        var foreground = AppServices.Get<IThemeService>().IsDark ? Colors.White : Colors.Black;
        AppWindow.TitleBar.ButtonForegroundColor = foreground;
        AppWindow.TitleBar.ButtonInactiveForegroundColor = Colors.Gray;
    }
}

internal static class AppServices
{
    public static T Get<T>()
        where T : notnull => App.Current.Services.GetRequiredService<T>();
}
