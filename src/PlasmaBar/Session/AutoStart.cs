using Microsoft.Win32;

namespace PlasmaBar.Session;

/// <summary>Starts PlasmaBar next to Explorer at sign-in, for this user only.</summary>
public static class AutoStart
{
    /// <summary>Tells a second copy to exit without a message.</summary>
    public const string Argument = "--autostart";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PlasmaBar";

    public static bool IsEnabled
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is not null;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
            {
                key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {Argument}");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            FileLogger.Info($"Start with Windows: {value}.");
        }
    }
}
