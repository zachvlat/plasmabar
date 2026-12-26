using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlasmaBar.Session;

/// <summary>Ends the program behind a window at once, like Task Manager does.</summary>
internal static class TaskEnder
{
    private const string StoreAppFrame = "ApplicationFrameHost";

    /// <summary>
    /// The processes that may be ended for these windows. Leaves out PlasmaBar and
    /// the Windows shell: ending Explorer for a folder window would also take the
    /// desktop away.
    /// </summary>
    public static IReadOnlyList<int> FindProcesses(IEnumerable<IntPtr> windows)
    {
        int shell = GetProcessId(GetShellWindow());
        return windows
            .Select(FindProcess)
            .Where(id => id != 0 && id != shell && id != Environment.ProcessId)
            .Distinct()
            .ToList();
    }

    /// <summary>Returns false when Windows did not allow it.</summary>
    public static bool End(IEnumerable<int> processes)
    {
        bool allEnded = true;
        foreach (int id in processes)
        {
            try
            {
                using Process process = Process.GetProcessById(id);
                FileLogger.Info($"End task: {process.ProcessName} ({id}).");

                // Not its child processes: those can be unrelated programs that
                // were started from a file manager or terminal.
                process.Kill();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // It has already ended.
            }
            catch (Win32Exception ex)
            {
                FileLogger.Warn($"End task: could not end process {id} ({ex.Message}).");
                allEnded = false;
            }
        }

        return allEnded;
    }

    private static int FindProcess(IntPtr window)
    {
        if (GetText(window, GetClassName) == "Ghost")
        {
            return FindFrozenProcess(window);
        }

        int owner = GetProcessId(window);
        try
        {
            using Process process = Process.GetProcessById(owner);
            if (!process.ProcessName.Equals(StoreAppFrame, StringComparison.OrdinalIgnoreCase))
            {
                return owner;
            }
        }
        catch (ArgumentException)
        {
            return 0;
        }

        // One process draws the frames of all Store apps. The app itself owns a
        // window inside its frame.
        int app = 0;
        EnumChildWindows(window, (child, _) =>
        {
            int id = GetProcessId(child);
            app = id == owner ? 0 : id;
            return app == 0;
        }, IntPtr.Zero);
        return app;
    }

    /// <summary>
    /// Windows covers a frozen window with a stand-in from its own process, titled
    /// "Title (Not Responding)". Finds the program that is really frozen, or
    /// returns 0 when that is not certain.
    /// </summary>
    private static int FindFrozenProcess(IntPtr standIn)
    {
        string title = GetText(standIn, GetWindowText);
        var frozen = new List<(string Title, int Process)>();
        EnumWindows((window, _) =>
        {
            if (window != standIn && IsHungAppWindow(window) &&
                GetText(window, GetWindowText) is { Length: > 0 } text && title.StartsWith(text, StringComparison.Ordinal))
            {
                frozen.Add((text, GetProcessId(window)));
            }

            return true;
        }, IntPtr.Zero);

        // "Report" also matches the stand-in of "Report 2"; the longest title is the right one.
        int[] best = frozen
            .Where(f => f.Title.Length == frozen.Max(o => o.Title.Length))
            .Select(f => f.Process)
            .Distinct()
            .ToArray();
        return best.Length == 1 ? best[0] : 0;
    }

    private static string GetText(IntPtr window, Func<IntPtr, char[], int, int> read)
    {
        var buffer = new char[512];
        return new string(buffer, 0, read(window, buffer, buffer.Length));
    }

    private static int GetProcessId(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out int id);
        return id;
    }

    private delegate bool EnumProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, [Out] char[] text, int length);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, [Out] char[] text, int length);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);
}
