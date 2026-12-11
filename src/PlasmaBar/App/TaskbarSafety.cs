using System.Runtime.InteropServices;

namespace PlasmaBar;

/// <summary>
/// Last-resort taskbar restoration that does not depend on ManagedShell or WPF
/// still being healthy. Used from crash handlers, session ending and shutdown.
/// </summary>
public static class TaskbarSafety
{
    private const int AbmGetState = 0x00000004;
    private const int AbmSetState = 0x0000000A;
    private const int AbsAlwaysOnTop = 0x00000002;
    private const int SwShow = 5;

    private static int? _startupState;

    /// <summary>
    /// Records the taskbar's current AppBar state before we hide it, so crash
    /// restoration can put the user's auto-hide preference back exactly.
    /// </summary>
    public static void CaptureStartupState()
    {
        try
        {
            IntPtr hWnd = FindWindow("Shell_TrayWnd", null);
            if (hWnd == IntPtr.Zero)
            {
                return;
            }

            var data = new AppBarData
            {
                cbSize = (uint)Marshal.SizeOf<AppBarData>(),
                hWnd = hWnd
            };

            _startupState = (int)SHAppBarMessage(AbmGetState, ref data);
            FileLogger.Info($"Captured Explorer taskbar state: {_startupState.Value}.");
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not capture the Explorer taskbar state.", ex);
        }
    }

    public static void Restore()
    {
        try
        {
            int state = _startupState ?? AbsAlwaysOnTop;

            ShowTaskbar(FindWindow("Shell_TrayWnd", null), state);

            IntPtr secondary = IntPtr.Zero;
            while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                ShowTaskbar(secondary, state);
            }
        }
        catch (Exception ex)
        {
            FileLogger.Error("Failed to restore the Windows taskbar", ex);
        }
    }

    private static void ShowTaskbar(IntPtr hWnd, int state)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        var data = new AppBarData
        {
            cbSize = (uint)Marshal.SizeOf<AppBarData>(),
            hWnd = hWnd,
            lParam = (IntPtr)state
        };

        _ = SHAppBarMessage(AbmSetState, ref data);
        _ = ShowWindow(hWnd, SwShow);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(int dwMessage, ref AppBarData pData);

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public Rect rc;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
