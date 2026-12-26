using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PlasmaBar.Guard;

/// <summary>
/// Starts Explorer as the desktop. Explorer only opens a folder window when a
/// different shell is registered for the user, so the registration is switched to
/// Explorer until its taskbar appears, then put back.
/// </summary>
internal static class ExplorerFallback
{
    private const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string ShellValue = "Shell";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);

    public static bool Start()
    {
        if (IsTaskbarPresent())
        {
            FileLogger.Info("A taskbar is already running; Explorer is not needed.");
            return true;
        }

        object? previous = null;
        RegistryValueKind previousKind = RegistryValueKind.String;
        RegistryKey? key = null;

        try
        {
            try
            {
                key = Registry.CurrentUser.OpenSubKey(WinlogonKey, writable: true);
                previous = key?.GetValue(ShellValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

                if (previous is not null)
                {
                    previousKind = key!.GetValueKind(ShellValue);
                    FileLogger.Info($"Temporarily replacing the registered shell \"{previous}\".");
                    key.SetValue(ShellValue, "explorer.exe", RegistryValueKind.String);
                }
            }
            catch (Exception ex)
            {
                FileLogger.Error("Could not switch the registered shell; trying Explorer anyway.", ex);
            }

            string explorer = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using Process? process = Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false });

            var elapsed = Stopwatch.StartNew();
            while (elapsed.Elapsed < StartTimeout)
            {
                if (IsTaskbarPresent())
                {
                    FileLogger.Info("Explorer is running as the desktop.");
                    return true;
                }

                Thread.Sleep(250);
            }

            FileLogger.Error("Explorer started, but its taskbar did not appear.");
            return false;
        }
        catch (Exception ex)
        {
            FileLogger.Fatal("Could not start Explorer.", ex);
            return false;
        }
        finally
        {
            try
            {
                if (previous is not null)
                {
                    key!.SetValue(ShellValue, previous, previousKind);
                    FileLogger.Info("Put the registered shell back.");
                }
            }
            catch (Exception ex)
            {
                FileLogger.Error($"Could not put the registered shell back to \"{previous}\".", ex);
            }

            key?.Dispose();
        }
    }

    private static bool IsTaskbarPresent() => FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);
}
