using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MaiFigure;

/// <summary>
/// Counts key presses for the typing bounce. It never looks at WHICH key was pressed: the key data
/// is not read at all, nothing is stored and nothing is logged. Only "a key went down" is passed on.
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private readonly HookProc _proc;   // kept alive so the GC can't collect the callback
    private readonly Action _onKeyDown;
    private IntPtr _hook;

    public KeyboardHook(Action onKeyDown)
    {
        _onKeyDown = onKeyDown;
        _proc = Callback;
    }

    public bool Enabled
    {
        get => _hook != IntPtr.Zero;
        set
        {
            if (value == Enabled) return;
            if (value)
            {
                _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
                if (_hook == IntPtr.Zero) Log.Write($"Typing bounce unavailable (error {Marshal.GetLastWin32Error()})");
            }
            else
            {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
        }
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        // lParam (which key) is deliberately never read.
        if (code >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN))
        {
            try { _onKeyDown(); } catch (Exception) { /* never block typing */ }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose() => Enabled = false;
}
