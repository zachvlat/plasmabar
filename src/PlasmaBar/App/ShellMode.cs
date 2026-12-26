using System.Diagnostics;
using System.Runtime.InteropServices;
using ManagedShell.Common.Helpers;

namespace PlasmaBar;

/// <summary>
/// Decides once, before any shell service starts, whether PlasmaBar is the
/// Windows shell (no Explorer) or a bar running alongside Explorer.
/// </summary>
public static class ShellMode
{
    public const string Argument = "--shell";

    public static bool IsActive { get; private set; }

    /// <summary>
    /// Must run before ShellManager is created: ManagedShell reads this flag while
    /// starting, and its tray host uses the same window class we test for here.
    /// </summary>
    public static void Initialize(string[] args)
    {
        if (!args.Contains(Argument, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        if (FindWindow("Shell_TrayWnd", null) != IntPtr.Zero)
        {
            FileLogger.Warn("Shell mode was requested, but another taskbar is running. Running alongside it instead.");
            return;
        }

        IsActive = true;
        TaskbarSafety.IsNeeded = false;
        EnvironmentHelper.IsAppRunningAsShell = true;
        FileLogger.Info("Running as the Windows shell.");
    }

    /// <summary>
    /// True when Explorer provides the desktop. Neither shell mode nor bar mode
    /// answers this: PlasmaBar can also run as a bar under another shell.
    /// </summary>
    public static bool IsExplorerTheShell()
    {
        _ = GetWindowThreadProcessId(GetShellWindow(), out int processId);
        try
        {
            using Process process = Process.GetProcessById(processId);
            return process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Tells Windows the desktop is ready, which ends the sign-in screen.</summary>
    public static void SignalReady()
    {
        if (IsActive)
        {
            ShellHelper.SetShellReadyEvent();
            FileLogger.Info("Signalled that the shell is ready.");
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);
}
