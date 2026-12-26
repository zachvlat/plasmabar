using System.Runtime.InteropServices;

namespace PlasmaBar.Interop;

/// <summary>
/// Observes all mouse-button presses while a panel popup is open, so the popup
/// can close on a click anywhere outside it. A low-level hook is used because
/// the no-activate panel cannot rely on WPF's own popup capture: with
/// <c>StaysOpen=false</c> the click that dismisses the popup also reopens it
/// when it lands on the popup's own toggle button.
/// </summary>
internal sealed class MouseDownHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;

    private readonly LowLevelMouseProc _callback;
    private IntPtr _hook;
    private bool _disposed;

    public MouseDownHook()
    {
        _callback = HookCallback;
    }

    /// <summary>Raised with physical screen coordinates of the button press.</summary>
    public event Action<int, int>? MouseDown;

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

        _hook = SetWindowsHookEx(WH_MOUSE_LL, _callback, GetModuleHandle(null), 0);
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
        if (nCode >= 0)
        {
            int message = (int)wParam;

            if (message == WM_LBUTTONDOWN ||
                message == WM_RBUTTONDOWN ||
                message == WM_MBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                MouseDown?.Invoke(info.Point.X, info.Point.Y);
            }
        }

        // Never swallow the click: the application under the cursor must still
        // receive it, and the popup itself needs clicks on its own content.
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        MouseDown = null;
        Uninstall();
    }

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct
    {
        public Point Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int idHook,
        LowLevelMouseProc lpfn,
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
