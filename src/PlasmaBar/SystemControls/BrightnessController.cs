namespace PlasmaBar.SystemControls;

/// <summary>
/// Brightness of a built-in screen, through WMI. External monitors do not offer
/// this. WMI is slow, so everything here runs in the background.
/// </summary>
public sealed class BrightnessController
{
    private int _wanted = -1;
    private int _applying;

    /// <summary>Brightness from 0 to 100, or null when no screen supports it.</summary>
    public static Task<int?> GetAsync() => Task.Run<int?>(() =>
    {
        try
        {
            foreach (dynamic monitor in Query("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
            {
                // Not monitor.CurrentBrightness: .NET handles these generated
                // members correctly only the first time they are used.
                return (int)monitor.Properties_.Item("CurrentBrightness").Value;
            }
        }
        catch (Exception ex)
        {
            // WMI reports "not supported" as an error on most desktop PCs.
            FileLogger.Debug($"Brightness: not available ({ex.Message.Trim()}).");
        }

        return null;
    });

    /// <summary>Applies the newest value only, so dragging a slider never queues up.</summary>
    public void Set(int percent)
    {
        Interlocked.Exchange(ref _wanted, Math.Clamp(percent, 0, 100));
        if (Interlocked.Exchange(ref _applying, 1) == 1)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            do
            {
                try
                {
                    int value;
                    while ((value = Interlocked.Exchange(ref _wanted, -1)) >= 0)
                    {
                        foreach (dynamic monitor in Query("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                        {
                            dynamic input = monitor.Methods_.Item("WmiSetBrightness").InParameters.SpawnInstance_();
                            input.Properties_.Item("Timeout").Value = 0;
                            input.Properties_.Item("Brightness").Value = value;
                            monitor.ExecMethod_("WmiSetBrightness", input);
                        }
                    }
                }
                catch (Exception ex)
                {
                    FileLogger.Warn("Brightness: could not be changed.", ex);
                }

                Interlocked.Exchange(ref _applying, 0);
            }
            // A value that arrived just before the flag was cleared still counts.
            while (Volatile.Read(ref _wanted) >= 0 && Interlocked.Exchange(ref _applying, 1) == 0);
        });
    }

    private static dynamic Query(string query)
    {
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", throwOnError: true)!)!;
        return locator.ConnectServer(".", @"root\wmi").ExecQuery(query);
    }
}
