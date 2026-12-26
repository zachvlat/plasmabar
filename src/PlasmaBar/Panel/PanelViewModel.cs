using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PlasmaBar.Applets.Clock;
using PlasmaBar.Applets.SystemTray;
using PlasmaBar.Applets.TaskManager;
using PlasmaBar.Session;
using PlasmaBar.Settings;
using PlasmaBar.SystemControls;

namespace PlasmaBar.Panel;

/// <summary>
/// The small amount of state the panel itself owns: the live clock, the shared
/// task-button collection and the shared tray icons.
/// </summary>
public partial class PanelViewModel : ObservableObject, IDisposable
{
    private readonly DispatcherTimer _clockTimer;
    private readonly TaskManagerViewModel _taskManager;
    private readonly AppSettings _settings;

    [ObservableProperty]
    private string _timeText = string.Empty;

    [ObservableProperty]
    private string _dateText = string.Empty;

    [ObservableProperty]
    private bool _showDate;

    [ObservableProperty]
    private bool _showDesktopButton;

    [ObservableProperty]
    private bool _showVirtualDesktops;

    /// <summary>The user's own launcher picture, or null for the built-in one.</summary>
    [ObservableProperty]
    private ImageSource? _launcherIcon;

    private string? _launcherIconPath;

    public PanelViewModel(
        AppSettings settings,
        TaskManagerViewModel taskManager,
        SystemTrayViewModel systemTray,
        SystemControlsViewModel controls,
        VirtualDesktops desktops,
        bool isPrimary,
        Action toggleLauncher,
        Action toggleShowDesktop)
    {
        ToggleLauncher = toggleLauncher;
        ToggleShowDesktop = toggleShowDesktop;
        _settings = settings;
        _taskManager = taskManager;
        Tray = systemTray;
        Controls = controls;
        Desktops = desktops;
        IsPrimary = isPrimary;
        Calendar = new CalendarViewModel();

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start();

        ApplySettings();
    }

    /// <summary>Applies the settings that do not need a new panel window.</summary>
    public void ApplySettings()
    {
        // Two lines of text do not fit on a lower panel.
        ShowDate = _settings.ShowDate && (PanelLayout.IsVertical || _settings.PanelHeight >= 40);
        ShowDesktopButton = _settings.ShowDesktopButton;
        ShowVirtualDesktops = _settings.ShowVirtualDesktops && Desktops.IsAvailable;
        TaskManager.QueueRebuild();
        UpdateClock();
        _ = LoadLauncherIconAsync();
    }

    private async Task LoadLauncherIconAsync()
    {
        string? path = _settings.LauncherIcon;
        if (path == _launcherIconPath)
        {
            return;
        }

        _launcherIconPath = path;
        ImageSource? icon = path is null ? null : await Applets.Launcher.LauncherIcon.LoadAsync(path);

        // Another picture may have been chosen while this one was loading.
        if (path == _launcherIconPath)
        {
            LauncherIcon = icon;
        }
    }

    /// <summary>Opens or closes the launcher on this panel.</summary>
    public Action ToggleLauncher { get; }

    /// <summary>Minimizes all windows, or brings them back.</summary>
    public Action ToggleShowDesktop { get; }

    /// <summary>Live task buttons shown by the task manager applet.</summary>
    public TaskManagerViewModel TaskManager => _taskManager;

    /// <summary>Live notification-area icons, shared by every panel.</summary>
    public SystemTrayViewModel Tray { get; }

    /// <summary>Volume, network, battery and notifications, shared by every panel.</summary>
    public SystemControlsViewModel Controls { get; }

    /// <summary>Windows' virtual desktops, shared by every panel.</summary>
    public VirtualDesktops Desktops { get; }

    /// <summary>The month view shown by the clock applet's popup.</summary>
    public CalendarViewModel Calendar { get; }

    /// <summary>
    /// Balloons are shown by the primary panel only so they do not appear once
    /// per monitor.
    /// </summary>
    public bool IsPrimary { get; }

    private void UpdateClock()
    {
        DateTime now = DateTime.Now;

        string time = now.ToString(_settings.ClockFormat switch
        {
            ClockFormat.Hours24 => _settings.ShowSeconds ? "HH:mm:ss" : "HH:mm",
            ClockFormat.Hours12 => _settings.ShowSeconds ? "h:mm:ss tt" : "h:mm tt",
            _ => _settings.ShowSeconds ? "T" : "t"
        });
        string date = now.ToString("d");
        if (PanelLayout.IsVertical)
        {
            // A narrow panel has room for "9:41" above "AM", and no year.
            time = string.Join(Environment.NewLine, time.Split([' ', '\u202F', '\u00A0'], StringSplitOptions.RemoveEmptyEntries));
            string pattern = CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern;
            date = now.ToString(Regex.Replace(pattern, @"'[^']*'|\W*y+\W*", string.Empty));
        }

        // The setters ignore values that did not change.
        TimeText = time;
        DateText = date;
    }

    public void Dispose()
    {
        _clockTimer.Stop();
    }
}
