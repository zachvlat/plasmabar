using System.IO;

namespace PlasmaBar;

public static class AppPaths
{
    public const string AppName = "PlasmaBar";

    public static string RoamingDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    public static string LocalDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

    public static string SettingsFile => Path.Combine(RoamingDirectory, "settings.json");

    public static string LogsDirectory => Path.Combine(LocalDirectory, "logs");
}
