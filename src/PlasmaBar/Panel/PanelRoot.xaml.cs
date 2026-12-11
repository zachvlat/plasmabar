using System.Windows;
using System.Windows.Controls;

namespace PlasmaBar.Panel;

public partial class PanelRoot : UserControl
{
    public PanelRoot()
    {
        InitializeComponent();
    }

    /// <summary>Bubbled up to <see cref="PanelWindow"/>.</summary>
    public event EventHandler? ExitRequested;

    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}
