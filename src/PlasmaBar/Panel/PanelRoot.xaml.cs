using System.Windows;
using System.Windows.Controls;

namespace PlasmaBar.Panel;

public partial class PanelRoot : UserControl
{
    public PanelRoot()
    {
        InitializeComponent();

        if (ShellMode.IsActive)
        {
            ExitMenuItem.Header = "Exit to Explorer";
        }
    }

    /// <summary>Bubbled up to <see cref="PanelWindow"/>.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>Bubbled up to <see cref="PanelWindow"/>.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Bubbled up to <see cref="PanelWindow"/>.</summary>
    public event EventHandler? TaskManagerRequested;

    private void OnTaskManagerClick(object sender, RoutedEventArgs e) =>
        TaskManagerRequested?.Invoke(this, EventArgs.Empty);

    private void OnSettingsClick(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}
