using ManagedShell.Common.SupportingClasses;
using Microsoft.Win32;

namespace PlasmaBar.Session;

/// <summary>Starts the user's startup apps, which is the shell's job at sign-in.</summary>
public static class StartupApps
{
    private const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string SessionKey = @"Software\PlasmaBar\Session";

    /// <summary>
    /// Runs them once per sign-in, and only when PlasmaBar is the registered shell.
    /// Trying out shell mode in a session where they already ran must not start
    /// everything twice.
    /// </summary>
    public static void RunOncePerSignIn()
    {
        if (!ShellMode.IsActive || !IsRegisteredShell())
        {
            return;
        }

        // A volatile key disappears when the user signs out, so it survives the
        // guard restarting PlasmaBar but not the next sign-in.
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(
            SessionKey, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile);

        if (key.GetValue("StartupAppsStarted") is not null)
        {
            return;
        }

        key.SetValue("StartupAppsStarted", 1);
        FileLogger.Info("Starting the user's startup apps.");
        new StartupRunner().Run();
    }

    private static bool IsRegisteredShell()
    {
        using RegistryKey? user = Registry.CurrentUser.OpenSubKey(WinlogonKey);
        using RegistryKey? machine = Registry.LocalMachine.OpenSubKey(WinlogonKey);
        string? shell = user?.GetValue("Shell") as string ?? machine?.GetValue("Shell") as string;
        return shell?.Contains("PlasmaBar.Guard", StringComparison.OrdinalIgnoreCase) == true;
    }
}
