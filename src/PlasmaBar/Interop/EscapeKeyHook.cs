using System.Runtime.InteropServices;

namespace PlasmaBar.Interop;

/// <summary>
/// Installs a low-level keyboard hook only while a panel popup is open, so Esc
/// can dismiss it even though the panel and its popups never take activation.
/// </summary>
internal sealed class EscapeKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_ESCAPE = 0x1B;

    private readonly LowLevelKeyboardProc _callback;
    private IntPtr _hook;
    private bool _disposed;

    public EscapeKeyHook()
    {
        _callback = HookCallback;
    }

    public event Action? EscapePressed;

    public void SetEnabled(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (enabled)
        {
            Install();
        }
        else
        {
            Uninstall();
        }
    }

    private void Install()
    {
        if (_hook != IntPtr.Zero)
        {
            return;
        }

        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _callback, GetModuleHandle(null), 0);
    }

    private void Uninstall()
    {
        if (_hook == IntPtr.Zero)
        {
            return;
        }

        _ = UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 &&
            (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
        {
            int virtualKey = Marshal.ReadInt32(lParam);

            if (virtualKey == VK_ESCAPE)
            {
                EscapePressed?.Invoke();

                // The popup consumed this key; do not also deliver it to the
                // application that currently has focus.
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Uninstall();
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int idHook,
        LowLevelKeyboardProc lpfn,
        IntPtr hMod,
        uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hhk,
        int nCode,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
