using System.Windows;
using System.Windows.Controls;
using PlasmaBar.Panel;

namespace PlasmaBar.Applets.Launcher;

public partial class LauncherApplet : UserControl
{
    public LauncherApplet()
    {
        InitializeComponent();
    }

    private void OnClick(object sender, RoutedEventArgs e) => (DataContext as PanelViewModel)?.ToggleLauncher();
}
