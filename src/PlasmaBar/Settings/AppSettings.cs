using PlasmaBar.Desktop;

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

/// <summary>Highlight behind selected items and the active window's button.</summary>
public enum SelectionColor
{
    Accent,
    LightAccent
}

public enum PanelEdge
{
    Bottom,
    Top,
    Left,
    Right
}

public enum PanelMonitors
{
    All,
    Primary
}

/// <summary>What a click does on a button that stands for several windows.</summary>
public enum GroupClick
{
    Cycle,
    Previews
}

public enum ClockFormat
{
    System,
    Hours24,
    Hours12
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
    /// <summary>
    /// Panel height, or its width at the left or right edge, in
    /// device-independent pixels (32-64).
    /// </summary>
    public int PanelHeight { get; set; } = 44;

    public PanelEdge PanelEdge { get; set; } = PanelEdge.Bottom;

    public PanelMonitors PanelMonitors { get; set; } = PanelMonitors.All;

    /// <summary>Each panel lists only the windows on its own monitor.</summary>
    public bool TasksFromOwnMonitor { get; set; }

    /// <summary>One button per app instead of one per window.</summary>
    public bool GroupTasks { get; set; } = true;

    public GroupClick GroupClick { get; set; } = GroupClick.Cycle;

    /// <summary>Titles next to the icons of open windows, at the top or bottom edge.</summary>
    public bool TaskLabels { get; set; }

    /// <summary>Every tray icon on the panel, instead of some behind an arrow.</summary>
    public bool ShowAllTrayIcons { get; set; }

    /// <summary>Buttons for Windows' virtual desktops (not when PlasmaBar is the shell).</summary>
    public bool ShowVirtualDesktops { get; set; }

    public ClockFormat ClockFormat { get; set; } = ClockFormat.System;

    public bool ShowSeconds { get; set; }

    /// <summary>At the top or bottom edge this needs a panel height of at least 40.</summary>
    public bool ShowDate { get; set; } = true;

    public bool ShowDesktopButton { get; set; } = true;

    /// <summary>Picture for the launcher button; null uses the built-in one.</summary>
    public string? LauncherIcon { get; set; }

    /// <summary>Tapping the Windows key opens the launcher instead of Windows' Start menu.</summary>
    public bool WinKeyOpensLauncher { get; set; } = true;

    /// <summary>Program that "Task Manager" opens; null is the one in Windows.</summary>
    public string? TaskManagerPath { get; set; }

    /// <summary>System, Light or Dark.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>The current Windows accent color, or Breeze blue.</summary>
    public AccentSource AccentSource { get; set; } = AccentSource.Windows;

    public SelectionColor SelectionColor { get; set; } = SelectionColor.Accent;

    /// <summary>
    /// Lighter accent for the box dragged over desktop icons. Changes Windows' own
    /// highlight colours, which older programs also use for selected text.
    /// </summary>
    public bool LightDesktopSelection { get; set; }

    /// <summary>Windows' colours from before the option above; null while it is off.</summary>
    public Dictionary<string, string>? OriginalWindowsColors { get; set; }

    /// <summary>Collect notifications without showing banners.</summary>
    public bool DoNotDisturb { get; set; }

    /// <summary>Hide the Explorer taskbar while PlasmaBar is running.</summary>
    public bool HideExplorerTaskbar { get; set; } = true;

    /// <summary>Pinned launchers, in the order they are shown.</summary>
    public List<PinnedTask> PinnedTasks { get; set; } = new();

    /// <summary>
    /// Full left-to-right task order as grouping keys. Pinned and unpinned
    /// buttons share this list so a drag can put either kind anywhere.
    /// </summary>
    public List<string> TaskOrder { get; set; } = new();

    /// <summary>Launcher favorites as Windows app ids, in the order they are shown.</summary>
    public List<string> FavoriteApps { get; set; } = new();

    /// <summary>Desktop icon cells by full path, saved when the user moves icons.</summary>
    public Dictionary<string, DesktopCell> DesktopIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void Normalize()
    {
        PanelHeight = Math.Clamp(PanelHeight, 32, 64);

        PinnedTasks ??= new List<PinnedTask>();
        TaskOrder ??= new List<string>();

        FavoriteApps ??= new List<string>();

        // JSON loading creates a case-sensitive dictionary; paths are not.
        DesktopIcons = new Dictionary<string, DesktopCell>(
            DesktopIcons ?? new Dictionary<string, DesktopCell>(), StringComparer.OrdinalIgnoreCase);

        var seenPins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        PinnedTasks.RemoveAll(p =>
            p is null ||
            string.IsNullOrWhiteSpace(p.Key) ||
            !seenPins.Add(p.Key));

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TaskOrder.RemoveAll(k => string.IsNullOrWhiteSpace(k) || !seenKeys.Add(k));
    }
}
