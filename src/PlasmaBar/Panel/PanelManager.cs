using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using Microsoft.Win32;
using PlasmaBar.Applets.SystemTray;
using PlasmaBar.Applets.TaskManager;
using PlasmaBar.Interop;
using PlasmaBar.Session;
using PlasmaBar.Settings;
using PlasmaBar.SystemControls;

namespace PlasmaBar.Panel;

/// <summary>What the panel's buttons and menu do outside the panel.</summary>
public sealed record PanelActions(
    Action<AppBarScreen> ToggleLauncher, Action ToggleShowDesktop, Action OpenTaskManager, Action OpenSettings, Action Exit);

/// <summary>
/// Owns the panel windows. Rebuilds them when monitors come and go or when a
/// setting changes their size or place; other settings are applied in place.
/// </summary>
public sealed class PanelManager : IDisposable
{
    private readonly ShellManager _shell;
    private readonly AppSettings _settings;
    private readonly SystemTrayViewModel _tray;
    private readonly SystemControlsViewModel _controls;
    private readonly VirtualDesktops _desktops;
    private readonly PanelActions _actions;
    private readonly DispatcherTimer _displayTimer;
    private readonly List<(PanelWindow Window, PanelViewModel ViewModel)> _panels = new();
    private List<AppBarScreen> _screens = new();
    private string _layout = string.Empty;

    public PanelManager(
        ShellManager shell,
        AppSettings settings,
        SystemTrayViewModel tray,
        SystemControlsViewModel controls,
        VirtualDesktops desktops,
        PanelActions actions)
    {
        _shell = shell;
        _settings = settings;
        _tray = tray;
        _controls = controls;
        _desktops = desktops;
        _actions = actions;

        // One monitor change raises several events.
        _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _displayTimer.Tick += (_, _) =>
        {
            _displayTimer.Stop();
            _shell.FullScreenHelper.NotifyScreensChanged();
            RebuildIfNeeded();
        };

        RebuildIfNeeded();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _shell.TasksService.MonitorChanged += OnWindowMonitorChanged;
    }

    /// <summary>The task buttons that Win+1 to Win+9 refer to.</summary>
    public TaskManagerViewModel PrimaryTasks =>
        (_panels.FirstOrDefault(p => p.ViewModel.IsPrimary).ViewModel ?? _panels[0].ViewModel).TaskManager;

    /// <summary>The monitor the mouse is on, or the main one if that has no panel.</summary>
    public AppBarScreen ScreenInUse
    {
        get
        {
            _ = Win32.GetCursorPos(out Win32.Point mouse);
            return _screens.FirstOrDefault(s => s.Bounds.Contains(mouse.X, mouse.Y)) ??
                   _screens.FirstOrDefault(s => s.Primary) ?? _screens[0];
        }
    }

    public void ApplySettings()
    {
        PanelLayout.Apply(_settings);

        if (!RebuildIfNeeded())
        {
            foreach ((_, PanelViewModel viewModel) in _panels)
            {
                viewModel.ApplySettings();
            }
        }
    }

    private bool RebuildIfNeeded()
    {
        List<AppBarScreen> screens = AppBarScreen.FromAllScreens()
            .Where(s => s.Primary || _settings.PanelMonitors == PanelMonitors.All)
            .ToList();

        // Windows also announces display changes that change nothing for us.
        string layout = $"{_settings.PanelHeight} {_settings.PanelEdge} {_settings.TasksFromOwnMonitor} " +
                        string.Join(" ", screens.Select(s => $"{s.DeviceName} {s.HMonitor} {s.Bounds} {s.Primary}"));
        if (screens.Count == 0 || layout == _layout)
        {
            return false;
        }

        _layout = layout;
        _screens = screens;
        ClosePanels();
        PanelLayout.Apply(_settings);

        foreach (AppBarScreen screen in screens)
        {
            ShowPanel(screen);
        }

        FileLogger.Info($"Panel shown on {_panels.Count} monitor(s), height {_settings.PanelHeight}, edge {_settings.PanelEdge}.");
        return true;
    }

    private void ShowPanel(AppBarScreen screen)
    {
        var tasks = new TaskManagerViewModel(
            _shell.Tasks, _settings, _settings.TasksFromOwnMonitor ? screen.HMonitor : null);
        tasks.Saved += OnTasksSaved;

        var viewModel = new PanelViewModel(
            _settings, tasks, _tray, _controls, _desktops, screen.Primary,
            () => _actions.ToggleLauncher(screen), _actions.ToggleShowDesktop);

        var window = new PanelWindow(
            _shell.AppBarManager,
            _shell.ExplorerHelper,
            _shell.FullScreenHelper,
            screen,
            PanelLayout.Edge,
            _settings.PanelHeight,
            viewModel);
        window.ExitRequested += (_, _) => _actions.Exit();
        window.TaskManagerRequested += (_, _) => _actions.OpenTaskManager();
        window.SettingsRequested += (_, _) => _actions.OpenSettings();

        // Show without taking focus away from whatever the user is doing.
        window.Show();
        window.UpdatePosition();

        // Tray icon owners use this to place their own menus. Clicking an icon
        // on another monitor updates it from that panel.
        if (screen.Primary)
        {
            _tray.SetTrayHost(window.WindowRect);
        }

        _panels.Add((window, viewModel));
    }

    private void ClosePanels()
    {
        foreach ((PanelWindow window, PanelViewModel viewModel) in _panels)
        {
            window.AllowClose = true;

            // Unloads the applets, which then close their popups.
            window.Content = null;
            window.Close();

            viewModel.TaskManager.Saved -= OnTasksSaved;
            viewModel.TaskManager.Dispose();
            viewModel.Dispose();
        }

        _panels.Clear();
    }

    /// <summary>Pins and button order are shared by every panel.</summary>
    private void OnTasksSaved(TaskManagerViewModel source)
    {
        foreach ((_, PanelViewModel viewModel) in _panels)
        {
            if (viewModel.TaskManager != source)
            {
                viewModel.TaskManager.QueueRebuild();
            }
        }
    }

    private void OnWindowMonitorChanged(object? sender, WindowEventArgs e)
    {
        if (_settings.TasksFromOwnMonitor)
        {
            foreach ((_, PanelViewModel viewModel) in _panels)
            {
                viewModel.TaskManager.QueueRebuild();
            }
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _displayTimer.Dispatcher.BeginInvoke(() =>
        {
            _displayTimer.Stop();
            _displayTimer.Start();
        });

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _shell.TasksService.MonitorChanged -= OnWindowMonitorChanged;
        _displayTimer.Stop();
        ClosePanels();
    }
}
