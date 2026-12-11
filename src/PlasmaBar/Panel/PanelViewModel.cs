using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.WindowsTasks;
using PlasmaBar.Applets.TaskManager;

namespace PlasmaBar.Panel;

/// <summary>
/// The small amount of state the panel itself owns: the live clock and the live
/// task-button collection. Applets that are still placeholders provide their own
/// static content.
/// </summary>
public partial class PanelViewModel : ObservableObject, IDisposable
{
    private readonly DispatcherTimer _clockTimer;
    private readonly TaskManagerViewModel _taskManager;

    [ObservableProperty]
    private string _timeText = string.Empty;

    [ObservableProperty]
    private string _dateText = string.Empty;

    public PanelViewModel(int panelHeight, Tasks tasks)
    {
        ShowDate = panelHeight >= 40;

        _taskManager = new TaskManagerViewModel(tasks);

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
        _taskManager.Dispose();
    }
}
