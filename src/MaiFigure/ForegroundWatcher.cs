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

    /// <summary>The foreground window when Fullscreen is true.</summary>
    public IntPtr FullscreenWindow { get; private set; }

    /// <summary>Class and process of the fullscreen window, for the log.</summary>
    public string FullscreenInfo { get; private set; } = "";

    /// <summary>Refreshes App and Fullscreen. Returns true when the foreground app changed.</summary>
    public bool Poll(IntPtr ownWindow)
    {
        IntPtr hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            // No foreground window (for example just after unlocking): never keep an old "fullscreen" answer.
            Fullscreen = false;
            FullscreenWindow = IntPtr.Zero;
            return false;
        }
        if (hwnd == ownWindow) return false;

        Fullscreen = IsFullscreen(hwnd, out string cls);
        FullscreenWindow = Fullscreen ? hwnd : IntPtr.Zero;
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

        if (Fullscreen) FullscreenInfo = $"{name} ({cls})";
        if (name == App) return false;
        App = name;
        return true;
    }

    // Shell windows that cover the screen without being a game or video: the desktop, taskbar,
    // Start menu, search, notification centre and task view.
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
        "ForegroundStaging", "TaskSwitcherWnd",
    };

    private static bool IsFullscreen(IntPtr hwnd, out string cls)
    {
        var sb = new StringBuilder(128);
        Native.GetClassName(hwnd, sb, sb.Capacity);
        cls = sb.ToString();
        if (hwnd == Native.GetShellWindow() || hwnd == Native.GetDesktopWindow()) return false;
        if (ShellClasses.Contains(cls) || !Native.IsWindowVisible(hwnd)) return false;

        if (!Native.GetWindowRect(hwnd, out var r)) return false;
        var screen = Screen.FromHandle(hwnd).Bounds;
        // Exactly the monitor's size. A maximised window is bigger by its hidden borders (or
        // smaller than the screen when the taskbar shows), so it doesn't count.
        return r.Left == screen.Left && r.Top == screen.Top && r.Right == screen.Right && r.Bottom == screen.Bottom;
    }
}
