using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlasmaBar.Guard;

/// <summary>
/// Used while PlasmaBar runs next to Explorer. Brings the Windows taskbar back when
/// PlasmaBar was killed or crashed too hard to do it itself.
/// </summary>
internal static class TaskbarWatch
{
    public static int Run(int processId, int taskbarState)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            process.WaitForExit();
        }
        catch (ArgumentException)
        {
            // It ended before we got here.
        }

        // A new copy may have taken over already, and hides the taskbar on purpose.
        if (Mutex.TryOpenExisting(AppPaths.InstanceMutex, out Mutex? running))
        {
            running.Dispose();
            return 0;
        }

        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar != IntPtr.Zero && !IsWindowVisible(taskbar))
        {
            FileLogger.Warn("PlasmaBar ended without restoring the Windows taskbar; restoring it.");
            TaskbarSafety.Restore(taskbarState);
        }

        return 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
}
