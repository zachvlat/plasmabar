namespace PlasmaBar.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark
}

public enum AccentSource
{
    Breeze,
    Windows
}

/// <summary>
/// A pinned task-bar launcher. Pins are stored as the same grouping key used by
/// the live task list, plus everything needed to launch and render the app while
/// it is not running.
/// </summary>
public sealed class PinnedTask
{
    /// <summary>Grouping key: "aumid:...", "exe:..." or "hwnd:...".</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Name shown in the tooltip and context-menu header.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Executable path, or "appx:&lt;AUMID&gt;" for packaged apps.</summary>
    public string LaunchTarget { get; set; } = string.Empty;

    /// <summary>AUMID for packaged apps and AUMID-tagged Win32 windows.</summary>
    public string? AppUserModelID { get; set; }

    /// <summary>Executable path used to match a running window to this pin.</summary>
    public string? ExecutablePath { get; set; }

    public bool IsUwp { get; set; }
}

public sealed class AppSettings
{
    /// <summary>Panel height in device-independent pixels (32-64).</summary>
    public int PanelHeight { get; set; } = 44;

    /// <summary>System, Light or Dark.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Breeze blue or the current Windows accent color.</summary>
    public AccentSource AccentSource { get; set; } = AccentSource.Breeze;

    /// <summary>Hide the Explorer taskbar while PlasmaBar is running.</summary>
    public bool HideExplorerTaskbar { get; set; } = true;

    /// <summary>Pinned launchers, in the order they are shown.</summary>
    public List<PinnedTask> PinnedTasks { get; set; } = new();

    /// <summary>
    /// Full left-to-right task order as grouping keys. Pinned and unpinned
    /// buttons share this list so a drag can put either kind anywhere.
    /// </summary>
    public List<string> TaskOrder { get; set; } = new();

    public void Normalize()
    {
        PanelHeight = Math.Clamp(PanelHeight, 32, 64);

        PinnedTasks ??= new List<PinnedTask>();
        TaskOrder ??= new List<string>();

        var seenPins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        PinnedTasks.RemoveAll(p =>
            p is null ||
            string.IsNullOrWhiteSpace(p.Key) ||
            !seenPins.Add(p.Key));

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TaskOrder.RemoveAll(k => string.IsNullOrWhiteSpace(k) || !seenKeys.Add(k));
    }
}
