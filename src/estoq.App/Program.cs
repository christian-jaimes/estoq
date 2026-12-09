using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Estoq.App;

/// <summary>
/// Entry point (the XAML-generated one is switched off with DISABLE_XAML_GENERATED_MAIN in the project file). estoq runs once: a second launch hands its
/// activation to the running copy, which brings its window forward, and exits without showing anything (docs/features/app-shell.md, "Window").
/// </summary>
public static class Program
{
    /// <summary>Same key in every process; the first one to register it is the running instance.</summary>
    private const string InstanceKey = "estoq-main-instance";

    [STAThread]
    private static int Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        if (RedirectToRunningInstance())
        {
            return 0;
        }

        Application.Start(callbackParams =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }

    /// <summary>Registers this process as the running instance, or hands over to the one that already is. True when this process must exit.</summary>
    private static bool RedirectToRunningInstance()
    {
        var arguments = AppInstance.GetCurrent().GetActivatedEventArgs();
        var running = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (running.IsCurrent)
        {
            // Fires on a background thread whenever another launch is redirected here.
            running.Activated += (_, _) => App.OnSecondLaunch();
            return false;
        }

        Redirect(running, arguments);
        return true;
    }

    /// <summary>
    /// Redirecting must not block the STA thread (the call waits on the other process), so it runs on a worker while this thread waits for it
    /// through COM, which keeps pumping messages.
    /// </summary>
    private static void Redirect(AppInstance running, AppActivationArguments arguments)
    {
        var done = CreateEvent(IntPtr.Zero, true, false, null);
        _ = Task.Run(() =>
        {
            try
            {
                running.RedirectActivationToAsync(arguments).AsTask().Wait();
            }
            catch (Exception)
            {
                // The running copy did not answer; this launch just ends.
            }
            finally
            {
                _ = SetEvent(done);
            }
        });

        // Lets the running copy take the foreground when it shows its window.
        _ = AllowSetForegroundWindow((int)running.ProcessId);
        _ = CoWaitForMultipleObjects(0, uint.MaxValue, 1, [done], out _);
        _ = CloseHandle(done);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateEvent(IntPtr attributes, bool manualReset, bool initialState, string? name);

    [DllImport("kernel32.dll")]
    private static extern bool SetEvent(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("ole32.dll")]
    private static extern uint CoWaitForMultipleObjects(uint flags, uint milliseconds, ulong handleCount, IntPtr[] handles, out uint index);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
