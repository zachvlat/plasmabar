using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlasmaBar.Settings;

public static class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                string json = File.ReadAllText(AppPaths.SettingsFile);
                AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (settings is not null)
                {
                    settings.Normalize();

                    // Buttons of single windows from an earlier session.
                    settings.TaskOrder.RemoveAll(k => k.StartsWith("hwnd:", StringComparison.Ordinal));
                    FileLogger.Info($"Loaded settings from {AppPaths.SettingsFile}");
                    return settings;
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Error("Could not load settings; using defaults.", ex);
        }

        var defaults = new AppSettings();
        defaults.Normalize();
        return defaults;
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            settings.Normalize();
            Directory.CreateDirectory(AppPaths.RoamingDirectory);
            string json = JsonSerializer.Serialize(settings, Options);
            File.WriteAllText(AppPaths.SettingsFile, json);
        }
        catch (Exception ex)
        {
            FileLogger.Error("Could not save settings.", ex);
        }
    }
}
