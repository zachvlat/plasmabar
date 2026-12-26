using System.IO;

namespace PlasmaBar;

public static class AppPaths
{
    public const string AppName = "PlasmaBar";

    /// <summary>Exists while a copy of PlasmaBar runs in this session.</summary>
    public const string InstanceMutex = @"Local\PlasmaBar-9B3D2C47-6E2A-4F91-8A4C-0D6C2B7E51A3";

    public static string RoamingDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    public static string LocalDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

    public static string SettingsFile => Path.Combine(RoamingDirectory, "settings.json");

    public static string LogsDirectory => Path.Combine(LocalDirectory, "logs");
}
