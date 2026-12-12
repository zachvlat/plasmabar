using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PlasmaBar.Applets.Clock;
using PlasmaBar.Applets.SystemTray;
using PlasmaBar.Applets.TaskManager;

namespace PlasmaBar.Panel;

/// <summary>
/// The small amount of state the panel itself owns: the live clock, the shared
/// task-button collection and the shared tray icons.
/// </summary>
public partial class PanelViewModel : ObservableObject, IDisposable
{
    private readonly DispatcherTimer _clockTimer;
    private readonly TaskManagerViewModel _taskManager;

    [ObservableProperty]
    private string _timeText = string.Empty;

    [ObservableProperty]
    private string _dateText = string.Empty;

    public PanelViewModel(
        int panelHeight,
        TaskManagerViewModel taskManager,
        SystemTrayViewModel systemTray,
        bool isPrimary)
    {
        ShowDate = panelHeight >= 40;

        // Owned by AppHost: one instance is shared by every panel.
        _taskManager = taskManager;
        Tray = systemTray;
        IsPrimary = isPrimary;
        Calendar = new CalendarViewModel();

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start();

        UpdateClock();
    }

    /// <summary>Live task buttons shown by the task manager applet.</summary>
    public TaskManagerViewModel TaskManager => _taskManager;

    /// <summary>Live notification-area icons, shared by every panel.</summary>
    public SystemTrayViewModel Tray { get; }

    /// <summary>The month view shown by the clock applet's popup.</summary>
    public CalendarViewModel Calendar { get; }

    /// <summary>
    /// Balloons are shown by the primary panel only so they do not appear once
    /// per monitor.
    /// </summary>
    public bool IsPrimary { get; }

    /// <summary>Two lines of clock text fit when the panel is at least 40 px tall.</summary>
    public bool ShowDate { get; }

    private void UpdateClock()
    {
        DateTime now = DateTime.Now;

        string time = now.ToString("t");
        if (!string.Equals(TimeText, time, StringComparison.Ordinal))
        {
            TimeText = time;
        }

        string date = now.ToString("d");
        if (!string.Equals(DateText, date, StringComparison.Ordinal))
        {
            DateText = date;
        }
    }

    public void Dispose()
    {
        _clockTimer.Stop();
    }
}
