using System.Windows;
using Microsoft.Win32;
using PlasmaBar.Applets.Launcher;
using PlasmaBar.Interop;
using PlasmaBar.Session;

namespace PlasmaBar.Settings;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) => UpdateTitleBar();
    }

    private SettingsViewModel ViewModel => (SettingsViewModel)DataContext;

    private void OnChooseIcon(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Launcher icon", Filter = LauncherIcon.FileFilter };
        if (dialog.ShowDialog(this) == true)
        {
            ViewModel.LauncherIcon = dialog.FileName;
        }
    }

    private void OnResetIcon(object sender, RoutedEventArgs e) => ViewModel.LauncherIcon = null;

    private void OnChooseTaskManager(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Task Manager app", Filter = TaskManagerApp.FileFilter };
        if (dialog.ShowDialog(this) == true)
        {
            ViewModel.TaskManagerPath = dialog.FileName;
        }
    }

    private void OnResetTaskManager(object sender, RoutedEventArgs e) => ViewModel.TaskManagerPath = null;

    /// <summary>Windows draws the title bar, so the theme has to be passed on to it.</summary>
    public void UpdateTitleBar() => DwmApi.MatchTitleBarToTheme(this);
}
