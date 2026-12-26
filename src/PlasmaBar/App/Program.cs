using System.Windows;

namespace PlasmaBar;

/// <summary>
/// Custom entry point. WPF normally generates one that calls App.InitializeComponent
/// with no protection; we wrap it so a XAML/resource failure still logs and restores
/// the Windows taskbar before the process dies.
/// </summary>
internal static class Program
{
    [STAThread]
    public static void Main()
    {
        FileLogger.Initialize();
        FileLogger.Info("Process starting (pid " + Environment.ProcessId + ").");
        ShellMode.Initialize(Environment.GetCommandLineArgs());
        TaskbarSafety.CaptureStartupState();

        try
        {
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
        catch (Exception ex)
        {
            FileLogger.Fatal("Unhandled exception at application scope", ex);
            Environment.ExitCode = ShellExitCodes.Crash;
            TaskbarSafety.Restore();

            if (ShellMode.IsActive)
            {
                // A dialog would keep this process alive and stop the guard
                // from restarting the shell.
                return;
            }

            try
            {
                MessageBox.Show(
                    "PlasmaBar failed to start or unexpectedly stopped.\n\n" +
                    ex.Message +
                    "\n\nThe Windows taskbar has been restored.",
                    "PlasmaBar",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
                // Nothing more we can do.
            }
        }
    }
}
