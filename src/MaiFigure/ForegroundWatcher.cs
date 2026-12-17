using System.Diagnostics;
using System.Text;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>
/// Looks at which app is in front, and whether it covers the whole screen (a game or a video).
/// Only the process name is read. Nothing is logged or sent anywhere.
/// </summary>
internal sealed class ForegroundWatcher
{
    private IntPtr _lastHwnd;
    private uint _lastPid;

    /// <summary>Lower-case process name of the foreground app, such as "code" or "chrome".</summary>
    public string App { get; private set; } = "";

    public bool Fullscreen { get; private set; }

    /// <summary>Refreshes App and Fullscreen. Returns true when the foreground app changed.</summary>
    public bool Poll(IntPtr ownWindow)
    {
        IntPtr hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == ownWindow) return false;

        Fullscreen = IsFullscreen(hwnd);
        if (hwnd == _lastHwnd) return false;
        _lastHwnd = hwnd;

        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _lastPid) return false;
        _lastPid = pid;

        string name = "";
        try
        {
            using var p = Process.GetProcessById((int)pid);
            name = p.ProcessName.ToLowerInvariant();
        }
        catch (Exception) { /* process gone or not readable */ }

        if (name == App) return false;
        App = name;
        return true;
    }

    private static bool IsFullscreen(IntPtr hwnd)
    {
        if (hwnd == Native.GetShellWindow() || hwnd == Native.GetDesktopWindow()) return false;
        var cls = new StringBuilder(64);
        Native.GetClassName(hwnd, cls, cls.Capacity);
        string c = cls.ToString();
        if (c is "Progman" or "WorkerW" or "Shell_TrayWnd") return false; // the desktop and taskbar

        if (!Native.GetWindowRect(hwnd, out var r)) return false;
        var screen = Screen.FromHandle(hwnd).Bounds;
        return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
    }
}
