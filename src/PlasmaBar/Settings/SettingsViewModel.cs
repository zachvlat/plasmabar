using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using PlasmaBar.Session;

namespace PlasmaBar.Settings;

public sealed record Choice(string Text, object Value);

/// <summary>
/// Edits the live settings object. Every change is reported at once; the owner
/// decides when to apply and save it.
/// </summary>
public sealed class SettingsViewModel(AppSettings settings, Action changed) : ObservableObject
{
    public IReadOnlyList<Choice> Themes { get; } =
        [new("Windows", AppTheme.System), new("Light", AppTheme.Light), new("Dark", AppTheme.Dark)];

    public IReadOnlyList<Choice> Accents { get; } =
        [new("Windows", AccentSource.Windows), new("Breeze blue", AccentSource.Breeze)];

    public IReadOnlyList<Choice> SelectionColors { get; } =
        [new("Accent", SelectionColor.Accent), new("Lighter accent", SelectionColor.LightAccent)];

    public IReadOnlyList<Choice> DesktopSelections { get; } =
        [new("Windows", false), new("Lighter accent", true)];

    public IReadOnlyList<Choice> Edges { get; } =
        [
            new("Bottom", PanelEdge.Bottom), new("Top", PanelEdge.Top),
            new("Left", PanelEdge.Left), new("Right", PanelEdge.Right)
        ];

    public IReadOnlyList<Choice> GroupClicks { get; } =
        [new("Next window", GroupClick.Cycle), new("Show previews", GroupClick.Previews)];

    public IReadOnlyList<Choice> ClockFormats { get; } =
        [new("Windows", ClockFormat.System), new("24-hour", ClockFormat.Hours24), new("12-hour", ClockFormat.Hours12)];

    public IReadOnlyList<Choice> Monitors { get; } =
        [new("All monitors", PanelMonitors.All), new("Main monitor", PanelMonitors.Primary)];

    public AppTheme Theme { get => settings.Theme; set => Set(settings.Theme, value, v => settings.Theme = v); }

    public AccentSource AccentSource { get => settings.AccentSource; set => Set(settings.AccentSource, value, v => settings.AccentSource = v); }

    public SelectionColor SelectionColor { get => settings.SelectionColor; set => Set(settings.SelectionColor, value, v => settings.SelectionColor = v); }

    public bool LightDesktopSelection { get => settings.LightDesktopSelection; set => Set(settings.LightDesktopSelection, value, v => settings.LightDesktopSelection = v); }

    public int PanelHeight { get => settings.PanelHeight; set => Set(settings.PanelHeight, value, v => settings.PanelHeight = v); }

    public PanelEdge PanelEdge { get => settings.PanelEdge; set => Set(settings.PanelEdge, value, v => settings.PanelEdge = v); }

    public PanelMonitors PanelMonitors { get => settings.PanelMonitors; set => Set(settings.PanelMonitors, value, v => settings.PanelMonitors = v); }

    public bool TasksFromOwnMonitor { get => settings.TasksFromOwnMonitor; set => Set(settings.TasksFromOwnMonitor, value, v => settings.TasksFromOwnMonitor = v); }

    public bool GroupTasks { get => settings.GroupTasks; set => Set(settings.GroupTasks, value, v => settings.GroupTasks = v); }

    public GroupClick GroupClick { get => settings.GroupClick; set => Set(settings.GroupClick, value, v => settings.GroupClick = v); }

    /// <summary>A side panel is too narrow for titles.</summary>
    public bool CanShowTaskLabels => settings.PanelEdge is PanelEdge.Bottom or PanelEdge.Top;

    public bool TaskLabels { get => settings.TaskLabels; set => Set(settings.TaskLabels, value, v => settings.TaskLabels = v); }

    public bool ShowAllTrayIcons { get => settings.ShowAllTrayIcons; set => Set(settings.ShowAllTrayIcons, value, v => settings.ShowAllTrayIcons = v); }

    /// <summary>Explorer provides the virtual desktops.</summary>
    public bool CanUseVirtualDesktops { get; } = ShellMode.IsExplorerTheShell();

    public bool ShowVirtualDesktops { get => settings.ShowVirtualDesktops; set => Set(settings.ShowVirtualDesktops, value, v => settings.ShowVirtualDesktops = v); }

    public ClockFormat ClockFormat { get => settings.ClockFormat; set => Set(settings.ClockFormat, value, v => settings.ClockFormat = v); }

    public bool ShowSeconds { get => settings.ShowSeconds; set => Set(settings.ShowSeconds, value, v => settings.ShowSeconds = v); }

    public bool ShowDate { get => settings.ShowDate; set => Set(settings.ShowDate, value, v => settings.ShowDate = v); }

    public bool ShowDesktopButton { get => settings.ShowDesktopButton; set => Set(settings.ShowDesktopButton, value, v => settings.ShowDesktopButton = v); }

    /// <summary>Next to Explorer the Windows key belongs to the Start menu.</summary>
    public bool CanUseWinKey => ShellMode.IsActive;

    public bool WinKeyOpensLauncher { get => settings.WinKeyOpensLauncher; set => Set(settings.WinKeyOpensLauncher, value, v => settings.WinKeyOpensLauncher = v); }

    public string? LauncherIcon { get => settings.LauncherIcon; set => Set(settings.LauncherIcon, value, v => settings.LauncherIcon = v); }

    public bool HasLauncherIcon => LauncherIcon is not null;

    public string? TaskManagerPath { get => settings.TaskManagerPath; set => Set(settings.TaskManagerPath, value, v => settings.TaskManagerPath = v); }

    public bool HasTaskManager => TaskManagerPath is not null;

    public string TaskManagerName => TaskManagerPath is null ? "Windows" : Path.GetFileNameWithoutExtension(TaskManagerPath);

    /// <summary>Pointless in shell mode: the shell always starts at sign-in.</summary>
    public bool CanStartWithWindows => !ShellMode.IsActive;

    public bool StartWithWindows
    {
        get => AutoStart.IsEnabled;
        set
        {
            AutoStart.IsEnabled = value;
            OnPropertyChanged();
        }
    }

    private void Set<T>(T current, T value, Action<T> assign)
    {
        if (!EqualityComparer<T>.Default.Equals(current, value))
        {
            assign(value);
            OnPropertyChanged(string.Empty);
            changed();
        }
    }
}
