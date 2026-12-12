using System.Windows;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTray;
using PlasmaBar.Applets.SystemTray;
using PlasmaBar.Applets.TaskManager;
using PlasmaBar.Panel;
using PlasmaBar.Settings;
using PlasmaBar.Theming;

namespace PlasmaBar;

/// <summary>
/// Owns the lifetime of the single ShellManager, the panel window and all
/// crash/exit paths. Keeping this out of App.xaml.cs makes the "always restore
/// the Windows taskbar" contract easy to audit.
/// </summary>
public sealed class AppHost : IDisposable
{
    private static readonly string MutexName = @"Local\PlasmaBar-9B3D2C47-6E2A-4F91-8A4C-0D6C2B7E51A3";

    private readonly Application _application;

    private Mutex? _mutex;
    private ShellManager? _shell;
    private readonly List<PanelWindow> _panels = new();
    private readonly List<PanelViewModel> _viewModels = new();
    private TaskManagerViewModel? _taskManager;
    private SystemTrayViewModel? _systemTray;
    private ThemeManager? _theme;
    private AppSettings _settings = new();

    private bool _disposed;
    private bool _shellDisposed;

    public AppHost(Application application)
    {
        _application = application;
    }

    public bool TryAcquireSingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);

        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;

            MessageBox.Show(
                "PlasmaBar is already running.",
                "PlasmaBar",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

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
        ShellLogger.Severity = LogSeverity.Debug;

        _settings = SettingsService.Load();
        FileLogger.Info($"Settings: height={_settings.PanelHeight}, theme={_settings.Theme}, " +
                        $"accent={_settings.AccentSource}, hideExplorerTaskbar={_settings.HideExplorerTaskbar}");

        _theme = new ThemeManager(_settings);
        _theme.Apply();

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

        // One task view model for every panel so pin/unpin and drag reorder are
        // reflected on all monitors immediately. The tray view model is shared
        // for the same reason: every panel shows the same live notification icons.
        _taskManager = new TaskManagerViewModel(_shell.Tasks, _settings);
        _systemTray = new SystemTrayViewModel(_shell.NotificationArea);

        if (_shell.NotificationArea.IsFailed)
        {
            FileLogger.Error("Notification area initialization failed; tray icons will not be available.");
        }
        else
        {
            FileLogger.Info("Notification area initialized; tray icons are hosted by the panel.");
        }

        if (_settings.HideExplorerTaskbar)
        {
            FileLogger.Info("Hiding the Explorer taskbar.");
            _shell.ExplorerHelper.HideExplorerTaskbar = true;
        }

        AppBarScreen primaryScreen = AppBarScreen.FromPrimaryScreen();
        FileLogger.Info($"Primary panel screen: {primaryScreen.DeviceName}, bounds={primaryScreen.Bounds}.");

        // ManagedShell hides Explorer's taskbar on every monitor, so mirror the
        // panel on all screens for now. Per-monitor task filtering and the
        // primary-only/every-monitor setting arrive in Phase 8.
        foreach (AppBarScreen screen in AppBarScreen.FromAllScreens())
        {
            var viewModel = new PanelViewModel(
                _settings.PanelHeight,
                _taskManager,
                _systemTray,
                screen.Primary);
            var panel = new PanelWindow(
                _shell.AppBarManager,
                _shell.ExplorerHelper,
                _shell.FullScreenHelper,
                screen,
                _settings.PanelHeight,
                viewModel);

            panel.ExitRequested += OnExitRequested;

            // Show without taking focus away from whatever the user is doing.
            panel.ShowActivated = false;
            panel.Show();
            panel.UpdatePosition();

            // Tray icon owners use this rect to place their own context menus.
            // Only the primary panel does this at startup; clicking an icon on
            // another monitor updates it from that panel.
            if (screen.Primary)
            {
                viewModel.Tray.SetTrayHost(panel.WindowRect);
            }

            _panels.Add(panel);
            _viewModels.Add(viewModel);

            FileLogger.Info($"Panel shown on {screen.DeviceName} " +
                            $"({(screen.Primary ? "primary" : "secondary")}).");
        }

        FileLogger.Info("Panel shown; startup complete.");

        StartTestHooksIfRequested();
    }

    /// <summary>
    /// Test hooks:
    ///   --smoke-test=SECONDS  start fully, then shut down gracefully.
    ///   --crash-test=SECONDS  start fully, then throw on the UI thread so the
    ///                         crash-safe taskbar restore path can be verified.
    /// Both leave the Windows taskbar restored.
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
                throw new InvalidOperationException("Intentional crash test.");
            });

            return;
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

    /// <summary>Win32-only restore used from crash handlers and session ending.</summary>
    public void EmergencyRestoreTaskbar()
    {
        FileLogger.Info("Emergency taskbar restore requested.");
        TaskbarSafety.Restore();
    }

    private void OnExitRequested(object? sender, EventArgs e)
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

        TaskbarSafety.Restore();

        if (!IsCrashTestRun)
        {
            MessageBox.Show(
                "PlasmaBar encountered an unexpected error.\n\n" +
                e.Exception.Message +
                "\n\nThe Windows taskbar has been restored.",
                "PlasmaBar",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        _application.Shutdown(1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        FileLogger.Fatal("Unhandled application exception", e.ExceptionObject as Exception);
        TaskbarSafety.Restore();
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
            TaskbarSafety.Restore();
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

            try
            {
                foreach (PanelWindow panel in _panels)
                {
                    panel.Close();
                }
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

            foreach (PanelViewModel viewModel in _viewModels)
            {
                viewModel.Dispose();
            }

            _panels.Clear();
            _viewModels.Clear();

            _systemTray?.Dispose();
            _systemTray = null;

            _taskManager?.Dispose();
            _taskManager = null;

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
