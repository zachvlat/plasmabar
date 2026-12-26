using System.Diagnostics;
using ManagedShell.Common.Helpers;

namespace PlasmaBar.Session;

/// <summary>
/// Lock, sign out and power. None of these force apps to close, so an app with
/// unsaved work can still stop them.
/// </summary>
public static class SessionActions
{
    public static void Lock() => ShellHelper.Lock();

    public static void SignOut()
    {
        FileLogger.Info("Session: signing out.");
        ShellHelper.Logoff();
    }

    public static void Sleep()
    {
        FileLogger.Info("Session: going to sleep.");
        System.Windows.Forms.Application.SetSuspendState(
            System.Windows.Forms.PowerState.Suspend, force: false, disableWakeEvent: false);
    }

    public static void Restart() => Shutdown("/r");

    public static void ShutDown() => Shutdown("/s");

    private static void Shutdown(string mode)
    {
        FileLogger.Info($"Session: running shutdown {mode}.");
        try
        {
            // "/t 0" is also what keeps shutdown.exe from forcing apps closed.
            using Process? process = Process.Start(new ProcessStartInfo("shutdown.exe", $"{mode} /t 0")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex)
        {
            FileLogger.Error("Session: could not run shutdown.exe.", ex);
        }
    }
}
