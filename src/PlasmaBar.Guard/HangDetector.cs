using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlasmaBar.Guard;

/// <summary>Notices when PlasmaBar still runs but no longer reacts.</summary>
internal sealed class HangDetector(int processId)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly Stopwatch _silence = Stopwatch.StartNew();

    /// <summary>Call every few seconds.</summary>
    public bool IsHung()
    {
        // PlasmaBar's tray window belongs to its main thread. Before it exists,
        // PlasmaBar is still starting.
        IntPtr window = FindTrayWindow();
        if (window == IntPtr.Zero || SendMessageTimeout(window, 0, 0, 0, 0, 2000, out _) != 0)
        {
            _silence.Restart();
        }

        return _silence.Elapsed > Limit;
    }

    private IntPtr FindTrayWindow()
    {
        IntPtr window = IntPtr.Zero;
        while ((window = FindWindowEx(IntPtr.Zero, window, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            _ = GetWindowThreadProcessId(window, out int owner);
            if (owner == processId)
            {
                return window;
            }
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll")]
    private static extern nint SendMessageTimeout(
        IntPtr window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
}
