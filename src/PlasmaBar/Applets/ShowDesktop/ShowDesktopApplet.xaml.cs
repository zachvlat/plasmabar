using System.Windows;
using System.Windows.Controls;
using PlasmaBar.Panel;

namespace PlasmaBar.Applets.ShowDesktop;

public partial class ShowDesktopApplet : UserControl
{
    public ShowDesktopApplet()
    {
        InitializeComponent();
    }

    private void OnClick(object sender, RoutedEventArgs e) => (DataContext as PanelViewModel)?.ToggleShowDesktop();
}
