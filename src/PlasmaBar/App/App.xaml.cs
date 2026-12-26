using System.Windows;

namespace PlasmaBar;

/// <summary>
/// Application entry point. All real work lives in <see cref="AppHost"/> so that
/// startup and crash-safe shutdown are testable and easy to audit.
/// </summary>
public partial class App : Application
{
    private AppHost? _host;
    private bool _sessionEnding;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _host = new AppHost(this);

        if (!_host.TryAcquireSingleInstance())
        {
            Shutdown(ShellExitCodes.AlreadyRunning);
            return;
        }

        try
        {
            _host.Start();
        }
        catch (Exception ex)
        {
            FileLogger.Fatal("Fatal error during startup", ex);
            _host.EmergencyRestoreTaskbar();

            if (!ShellMode.IsActive)
            {
                MessageBox.Show(
                    "PlasmaBar could not start.\n\n" + ex.Message +
                    "\n\nThe Windows taskbar has been restored.",
                    "PlasmaBar",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            Shutdown(ShellExitCodes.Crash);
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        FileLogger.Info("Windows session is ending; restoring the taskbar.");
        _sessionEnding = true;
        _host?.EmergencyRestoreTaskbar();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        _host = null;
        base.OnExit(e);

        if (_sessionEnding)
        {
            e.ApplicationExitCode = ShellExitCodes.SessionEnding;
        }
    }
}
