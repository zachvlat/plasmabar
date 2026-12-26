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
    /// False as the shell: there is no Explorer taskbar to restore, and
    /// Shell_TrayWnd is our own tray host. The guard handles recovery instead.
    /// </summary>
    public static bool IsNeeded { get; set; } = true;

    /// <summary>The state to restore.</summary>
    public static int State => _startupState ?? AbsAlwaysOnTop;

    /// <summary>
    /// Records the taskbar's current AppBar state before we hide it, so crash
    /// restoration can put the user's auto-hide preference back exactly.
    /// </summary>
    public static void CaptureStartupState()
    {
        if (!IsNeeded)
        {
            return;
        }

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

    public static void Restore() => Restore(State);

    public static void Restore(int state)
    {
        if (!IsNeeded)
        {
            return;
        }

        try
        {
            foreach (string name in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                IntPtr taskbar = IntPtr.Zero;
                while ((taskbar = FindWindowEx(IntPtr.Zero, taskbar, name, null)) != IntPtr.Zero)
                {
                    // Our own tray host has the same class name and lies on top.
                    _ = GetWindowThreadProcessId(taskbar, out int owner);
                    if (owner != Environment.ProcessId)
                    {
                        ShowTaskbar(taskbar, state);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Error("Failed to restore the Windows taskbar", ex);
        }
    }

    private static void ShowTaskbar(IntPtr hWnd, int state)
    {
        // First, because the message below also needs our own UI thread to respond.
        _ = ShowWindow(hWnd, SwShow);

        var data = new AppBarData
        {
            cbSize = (uint)Marshal.SizeOf<AppBarData>(),
            hWnd = hWnd,
            lParam = (IntPtr)state
        };

        _ = SHAppBarMessage(AbmSetState, ref data);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int processId);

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
