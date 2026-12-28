using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTray;
using PlasmaBar.Applets.SystemControls;
using PlasmaBar.Applets.SystemTray;
using PlasmaBar.Applets.TaskManager;
using PlasmaBar.Desktop;
using PlasmaBar.Launcher;
using PlasmaBar.Panel;
using PlasmaBar.Session;
using PlasmaBar.Settings;
using PlasmaBar.SystemControls;
using PlasmaBar.Theming;

namespace PlasmaBar;

/// <summary>
/// Owns the lifetime of the single ShellManager, the panel window and all
/// crash/exit paths. Keeping this out of App.xaml.cs makes the "always restore
/// the Windows taskbar" contract easy to audit.
/// </summary>
public sealed class AppHost : IDisposable
{
    private readonly Application _application;

    private Mutex? _mutex;
    private ShellManager? _shell;
    private PanelManager? _panels;
    private SettingsWindow? _settingsWindow;
    private DispatcherTimer? _settingsTimer;
    private SystemTrayViewModel? _systemTray;
    private SystemControlsViewModel? _controls;
    private ThemeManager? _theme;
    private DesktopManager? _desktop;
    private LauncherWindow? _launcher;
    private ShowDesktopService? _showDesktop;
    private VirtualDesktops? _virtualDesktops;
    private ShellHotKeys? _hotKeys;
    private AppSettings _settings = new();

    private bool _disposed;
    private bool _shellDisposed;

    public AppHost(Application application)
    {
        _application = application;
    }

    public bool TryAcquireSingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, AppPaths.InstanceMutex, out bool createdNew);

        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;

            if (!ShellMode.IsActive && !Environment.GetCommandLineArgs().Contains(AutoStart.Argument))
            {
                MessageBox.Show(
                    "PlasmaBar is already running.",
                    "PlasmaBar",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            return false;
        }

        return true;
    }

    public void Start()
    {
        FileLogger.Initialize();
        FileLogger.Info("=== PlasmaBar starting ===");
        FileLogger.Info("Command line: " + Environment.CommandLine);

        HookProcessEvents();

        ShellLogger.Log += OnManagedShellLog;
        ShellLogger.Severity = FileLogger.Verbose ? LogSeverity.Debug : LogSeverity.Info;

        _settings = SettingsService.Load();
        FileLogger.Info($"Settings: height={_settings.PanelHeight}, theme={_settings.Theme}, " +
                        $"accent={_settings.AccentSource}, hideExplorerTaskbar={_settings.HideExplorerTaskbar}");

        _theme = new ThemeManager(_settings);
        _theme.Apply();
        PanelLayout.Apply(_settings);

        // The tray service takes over notification icons from Explorer, so it
        // must only be enabled now that the tray applet is live.
        var config = new ShellConfig
        {
            EnableTasksService = true,
            AutoStartTasksService = true,
            MultiMonAwareTasksService = true,
            TaskIconSize = IconSize.Large,
            EnableTrayService = true,
            AutoStartTrayService = true,
            PinnedNotifyIcons = NotificationArea.DEFAULT_PINNED,
            EnableWin11DpiWorkaround = false
        };

        _shell = new ShellManager(config);
        FileLogger.Info("ShellManager initialized.");

        // Shared: every panel shows the same live notification icons.
        _systemTray = new SystemTrayViewModel(_shell.NotificationArea) { ShowAll = _settings.ShowAllTrayIcons };

        _controls = new SystemControlsViewModel(_settings)
        {
            AskPassword = (network, connect) => new WiFiPasswordWindow(network, connect).Show(),
            IsFullScreen = () => _shell.FullScreenHelper.FullScreenApps.Count > 0
        };

        _launcher = new LauncherWindow(_settings);
        _showDesktop = new ShowDesktopService(_shell.Tasks);
        _virtualDesktops = new VirtualDesktops();

        if (_shell.NotificationArea.IsFailed)
        {
            FileLogger.Error("Notification area initialization failed; tray icons will not be available.");
        }
        else
        {
            FileLogger.Info("Notification area initialized; tray icons are hosted by the panel.");
        }

        if (_settings.HideExplorerTaskbar && !ShellMode.IsActive)
        {
            FileLogger.Info("Hiding the Explorer taskbar.");
            StartTaskbarWatch();
            _shell.ExplorerHelper.HideExplorerTaskbar = true;
        }

        if (ShellMode.IsActive)
        {
            _desktop = new DesktopManager(_settings);
        }

        _panels = new PanelManager(
            _shell, _settings, _systemTray, _controls, _virtualDesktops,
            new PanelActions(
                _launcher.Toggle, _showDesktop.Toggle, () => TaskManagerApp.Open(_settings.TaskManagerPath), OpenSettings, Exit));

        RegisterHotKeys(_launcher, _panels, _showDesktop, _controls);

        ShellMode.SignalReady();
        StartupApps.RunOncePerSignIn();
        FileLogger.Info("Panel shown; startup complete.");

        StartTestHooksIfRequested();
    }

    /// <summary>
    /// Nothing in this process can run after it is killed, so the guard brings the
    /// taskbar back then. PlasmaBar also works without the guard next to it.
    /// </summary>
    private static void StartTaskbarWatch()
    {
        string guard = Path.Combine(AppContext.BaseDirectory, "PlasmaBar.Guard.exe");
        if (!File.Exists(guard))
        {
            return;
        }

        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(guard)
            {
                UseShellExecute = false,
                WorkingDirectory = Environment.SystemDirectory,
                ArgumentList = { "--watch", Environment.ProcessId.ToString(), TaskbarSafety.State.ToString() }
            });
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not start the taskbar watch.", ex);
        }
    }

    private void RegisterHotKeys(
        LauncherWindow launcher,
        PanelManager panels,
        ShowDesktopService showDesktop,
        SystemControlsViewModel controls)
    {
        void ToggleLauncher() => launcher.Toggle(panels.ScreenInUse);

        _hotKeys = new ShellHotKeys(winKeyTapped: ToggleLauncher) { WinKeyTap = _settings.WinKeyOpensLauncher };
        if (!ShellMode.IsActive)
        {
            return;
        }

        _hotKeys.Add('S', ToggleLauncher);
        _hotKeys.Add('D', showDesktop.Toggle);
        _hotKeys.Add('R', () => ShellHelper.ShowRunDialog("Run", "Type the name of a program, folder, document or website to open."));
        _hotKeys.Add('E', () => ShellHelper.StartProcess(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        _hotKeys.Add('A', controls.RequestToggle);
        _hotKeys.Add('N', controls.RequestToggle);

        // The keyboard's volume keys: mute, down and up.
        _hotKeys.AddRepeating(0xAD, controls.ToggleMute);
        _hotKeys.AddRepeating(0xAE, () => controls.ChangeVolume(-2));
        _hotKeys.AddRepeating(0xAF, () => controls.ChangeVolume(2));
        _hotKeys.Add('I', () => ShellHelper.StartProcess("ms-settings:"));

        for (int i = 0; i < 9; i++)
        {
            int index = i;
            _hotKeys.Add((char)('1' + i), () =>
            {
                TaskManagerViewModel tasks = panels.PrimaryTasks;
                if (index < tasks.Groups.Count)
                {
                    tasks.Groups[index].ActivateOrMinimize();
                }
            });
        }
    }

    /// <summary>
    /// Test hooks:
    ///   --smoke-test=SECONDS  start fully, then shut down gracefully.
    ///   --crash-test=SECONDS  start fully, then throw on the UI thread so the
    ///                         crash-safe taskbar restore path can be verified.
    ///   --crash-test-background=SECONDS  the same on another thread, which
    ///                         .NET does not let the app survive.
    ///   --hang-test=SECONDS   start fully, then stop reacting (for the guard).
    /// The first two leave the Windows taskbar restored.
    /// </summary>
    private void StartTestHooksIfRequested()
    {
        string[] args = Environment.GetCommandLineArgs();

        string? crashArg = args.FirstOrDefault(
            a => a.StartsWith("--crash-test", StringComparison.OrdinalIgnoreCase));

        if (crashArg is not null)
        {
            int seconds = ParseSeconds(crashArg, 5);
            FileLogger.Info($"Crash test mode: throwing on the UI thread in {seconds} seconds.");

            StartOneShotTimer(seconds, () =>
            {
                FileLogger.Info("Crash test: throwing intentional exception.");
                var error = new InvalidOperationException("Intentional crash test.");
                if (crashArg.StartsWith("--crash-test-background", StringComparison.OrdinalIgnoreCase))
                {
                    new Thread(() => throw error).Start();
                    return;
                }

                throw error;
            });

            return;
        }

        string? hangArg = args.FirstOrDefault(
            a => a.StartsWith("--hang-test", StringComparison.OrdinalIgnoreCase));

        if (hangArg is not null)
        {
            StartOneShotTimer(ParseSeconds(hangArg, 5), () =>
            {
                FileLogger.Info("Hang test: blocking the UI thread.");
                Thread.Sleep(Timeout.Infinite);
            });
        }

        string? smokeArg = args.FirstOrDefault(
            a => a.StartsWith("--smoke-test", StringComparison.OrdinalIgnoreCase));

        if (smokeArg is not null)
        {
            int seconds = ParseSeconds(smokeArg, 8);
            FileLogger.Info($"Smoke test mode: shutting down automatically in {seconds} seconds.");

            StartOneShotTimer(seconds, () =>
            {
                FileLogger.Info("Smoke test complete; requesting shutdown.");
                _application.Shutdown();
            });
        }
    }

    private void StartOneShotTimer(int seconds, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(seconds)
        };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };

        timer.Start();
    }

    private static int ParseSeconds(string argument, int fallback)
    {
        int equals = argument.IndexOf('=');
        if (equals >= 0 &&
            int.TryParse(argument[(equals + 1)..], out int parsed) &&
            parsed > 0)
        {
            return Math.Min(parsed, 120);
        }

        return fallback;
    }

    private static bool IsCrashTestRun =>
        Environment.GetCommandLineArgs().Any(
            a => a.StartsWith("--crash-test", StringComparison.OrdinalIgnoreCase));

    /// <summary>Restore used from crash handlers and session ending.</summary>
    public void EmergencyRestoreTaskbar()
    {
        FileLogger.Info("Emergency taskbar restore requested.");
        TaskbarSafety.Restore();

        try
        {
            // Otherwise ManagedShell hides the taskbar again within 0.1 seconds.
            if (_shell is not null)
            {
                _shell.ExplorerHelper.HideExplorerTaskbar = false;
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not restore the Explorer taskbar via ManagedShell.", ex);
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow is null)
        {
            // Dragging a slider reports many changes; apply and save them together.
            if (_settingsTimer is null)
            {
                _settingsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _settingsTimer.Tick += (_, _) => ApplySettings();
            }

            _settingsWindow = new SettingsWindow(new SettingsViewModel(_settings, () =>
            {
                _settingsTimer.Stop();
                _settingsTimer.Start();
            }));
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        _settingsWindow.Activate();
    }

    private void ApplySettings()
    {
        _settingsTimer?.Stop();

        // Before saving: it may add Windows' original colours to the settings.
        _theme?.Apply();
        SettingsService.Save(_settings);
        _settingsWindow?.UpdateTitleBar();
        if (_systemTray is not null)
        {
            _systemTray.ShowAll = _settings.ShowAllTrayIcons;
        }

        _panels?.ApplySettings();
        _desktop?.ApplySettings();

        if (_hotKeys is not null)
        {
            _hotKeys.WinKeyTap = _settings.WinKeyOpensLauncher;
        }
    }

    private void Exit()
    {
        FileLogger.Info("Exit requested from the panel menu.");
        _application.Dispatcher.BeginInvoke(new Action(() => _application.Shutdown()), DispatcherPriority.Normal);
    }

    #region Process events

    private void HookProcessEvents()
    {
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        _application.DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    private void UnhookProcessEvents()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        _application.DispatcherUnhandledException -= OnDispatcherUnhandledException;
        ShellLogger.Log -= OnManagedShellLog;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        FileLogger.Fatal("Unhandled UI exception", e.Exception);
        e.Handled = true;

        EmergencyRestoreTaskbar();

        if (!IsCrashTestRun && !ShellMode.IsActive)
        {
            MessageBox.Show(
                "PlasmaBar encountered an unexpected error.\n\n" +
                e.Exception.Message +
                "\n\nThe Windows taskbar has been restored.",
                "PlasmaBar",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        _application.Shutdown(ShellExitCodes.Crash);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        FileLogger.Fatal("Unhandled application exception", e.ExceptionObject as Exception);
        EmergencyRestoreTaskbar();
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        FileLogger.Error("Unobserved task exception", e.Exception);
        e.SetObserved();
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            FileLogger.Warn("Process is exiting without a graceful shutdown; restoring the taskbar.");
            EmergencyRestoreTaskbar();
        }
    }

    private void OnManagedShellLog(object sender, LogEventArgs e)
    {
        switch (e.Severity)
        {
            case LogSeverity.Debug:
                FileLogger.Debug("ManagedShell: " + e.Message);
                break;
            case LogSeverity.Info:
                FileLogger.Info("ManagedShell: " + e.Message);
                break;
            case LogSeverity.Warning:
                FileLogger.Warn("ManagedShell: " + e.Message, e.Exception);
                break;
            case LogSeverity.Error:
                FileLogger.Error("ManagedShell: " + e.Message, e.Exception);
                break;
            case LogSeverity.Fatal:
                FileLogger.Fatal("ManagedShell: " + e.Message, e.Exception);
                break;
            default:
                FileLogger.Info("ManagedShell: " + e.Message);
                break;
        }
    }

    #endregion

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        FileLogger.Info("=== PlasmaBar shutting down ===");

        try
        {
            // Allow the panel window to close, then show Explorer's taskbar.
            if (_shell is not null)
            {
                try
                {
                    _shell.AppBarManager.SignalGracefulShutdown();
                }
                catch (Exception ex)
                {
                    FileLogger.Warn("Could not signal AppBars for shutdown.", ex);
                }

                try
                {
                    _shell.ExplorerHelper.HideExplorerTaskbar = false;
                }
                catch (Exception ex)
                {
                    FileLogger.Warn("Could not restore the Explorer taskbar via ManagedShell.", ex);
                }
            }

            if (_settingsTimer is { IsEnabled: true })
            {
                _settingsTimer.Stop();
                SettingsService.Save(_settings);
            }

            try
            {
                _panels?.Dispose();
                _virtualDesktops?.Dispose();
            }
            catch (Exception ex)
            {
                FileLogger.Warn("Could not close a panel window.", ex);
            }

            // Belt and braces: restore via Win32 even if anything above failed.
            TaskbarSafety.Restore();
        }
        finally
        {
            UnhookProcessEvents();

            _hotKeys?.Dispose();
            _hotKeys = null;

            _launcher?.Dispose();
            _launcher = null;

            _desktop?.Dispose();
            _desktop = null;

            _controls?.Dispose();
            _controls = null;

            _systemTray?.Dispose();
            _systemTray = null;

            PopupCoordinator.Instance.Dispose();

            _theme?.Dispose();

            if (_shell is not null && !_shellDisposed)
            {
                _shellDisposed = true;

                try
                {
                    _shell.Dispose();
                }
                catch (Exception ex)
                {
                    FileLogger.Error("Error disposing ShellManager.", ex);
                }
            }

            try
            {
                _mutex?.ReleaseMutex();
            }
            catch
            {
                // The mutex may not be owned if startup failed early.
            }

            _mutex?.Dispose();
            _mutex = null;

            FileLogger.Info("Shutdown complete.");
        }
    }
}
