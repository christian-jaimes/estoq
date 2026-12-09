using System.Drawing;
using System.Runtime.InteropServices;

namespace Estoq.App.Services;

/// <summary>
/// The notification-area (system tray) icon the app shows while its window is hidden (docs/features/app-shell.md, "Window"). Click or Open brings the
/// window back; Exit closes the app. Plain Shell_NotifyIcon on the main window's handle, so no extra package is needed.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint TrayMessage = 0x8001; // WM_APP + 1
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;
    private const uint WmNull = 0;
    private const uint NimAdd = 0;
    private const uint NimDelete = 2;
    private const uint NifMessage = 1;
    private const uint NifIcon = 2;
    private const uint NifTip = 4;
    private const uint MfString = 0;
    private const uint MfSeparator = 0x800;
    private const uint TpmRightButton = 0x2;
    private const uint TpmReturnCmd = 0x100;
    private const int SmCxSmIcon = 49;
    private const uint OpenCommand = 1;
    private const uint ExitCommand = 2;
    private const uint IconId = 1;

    private readonly IntPtr _window;
    private readonly Func<(string Open, string Exit)> _labels;
    private readonly Action _open;
    private readonly Action _exit;
    private readonly SubclassProc _subclass; // kept in a field so it is not collected while Windows holds it
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private IntPtr _icon;
    private bool _visible;
    private bool _disposed;

    public TrayIcon(IntPtr window, Func<(string Open, string Exit)> labels, Action open, Action exit)
    {
        _window = window;
        _labels = labels;
        _open = open;
        _exit = exit;
        _subclass = OnMessage;
        _ = SetWindowSubclass(_window, _subclass, UIntPtr.Zero, UIntPtr.Zero);
    }

    /// <summary>Puts the icon in the tray.</summary>
    public void Show()
    {
        if (_visible || _disposed)
        {
            return;
        }

        _icon = _icon == IntPtr.Zero ? LoadAppIcon() : _icon;
        var data = Data();
        data.uFlags = NifMessage | NifIcon | NifTip;
        data.uCallbackMessage = TrayMessage;
        data.hIcon = _icon;
        data.szTip = "estoq";
        _visible = Shell_NotifyIcon(NimAdd, ref data);
    }

    /// <summary>Takes the icon out of the tray.</summary>
    public void Hide()
    {
        if (!_visible)
        {
            return;
        }

        var data = Data();
        _ = Shell_NotifyIcon(NimDelete, ref data);
        _visible = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Hide();
        _disposed = true;
        _ = RemoveWindowSubclass(_window, _subclass, UIntPtr.Zero);
        if (_icon != IntPtr.Zero)
        {
            _ = DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
    }

    private NotifyIconData Data() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
        hWnd = _window,
        uID = IconId,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private IntPtr OnMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        if (message == TrayMessage)
        {
            switch ((uint)(lParam.ToInt64() & 0xFFFF))
            {
                case WmLButtonUp:
                    _open();
                    return IntPtr.Zero;
                case WmRButtonUp:
                case WmContextMenu:
                    ShowMenu();
                    return IntPtr.Zero;
            }
        }
        else if (message == _taskbarCreated && _visible)
        {
            // Explorer restarted and the tray was rebuilt: add the icon again.
            _visible = false;
            Show();
        }

        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        var (open, exit) = _labels();
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            _ = AppendMenu(menu, MfString, (UIntPtr)OpenCommand, open);
            _ = AppendMenu(menu, MfSeparator, UIntPtr.Zero, null);
            _ = AppendMenu(menu, MfString, (UIntPtr)ExitCommand, exit);
            _ = GetCursorPos(out var point);

            // The window must be in the foreground or the menu would not close when the user clicks elsewhere.
            _ = SetForegroundWindow(_window);
            var command = TrackPopupMenuEx(menu, TpmRightButton | TpmReturnCmd, point.X, point.Y, _window, IntPtr.Zero);
            _ = PostMessage(_window, WmNull, IntPtr.Zero, IntPtr.Zero);
            switch (command)
            {
                case OpenCommand:
                    _open();
                    break;
                case ExitCommand:
                    _exit();
                    break;
            }
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    /// <summary>The gold Q mark from the brand assets at the small-icon size; the stock application icon if the file is missing.</summary>
    private static IntPtr LoadAppIcon()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Logos", "estoq-q-mark-gold.png");
            var size = Math.Max(16, GetSystemMetrics(SmCxSmIcon));
            using var source = new Bitmap(path);
            using var scaled = new Bitmap(source, size, size);
            return scaled.GetHicon();
        }
        catch (Exception)
        {
            return LoadIcon(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION
        }
    }

    private delegate IntPtr SubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr window, SubclassProc procedure, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr window, SubclassProc procedure, UIntPtr id);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);

    /// <summary>Puts the window in front of the others (after a click on the tray icon or a second launch).</summary>
    internal static void BringToForeground(IntPtr window) => _ = SetForegroundWindow(window);
}
