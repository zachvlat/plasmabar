using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PlasmaBar.Applets.TaskManager;

public partial class TaskManagerApplet : UserControl
{
    public TaskManagerApplet()
    {
        InitializeComponent();
    }

    private static TaskGroupViewModel? GetGroup(object sender) =>
        (sender as FrameworkElement)?.DataContext as TaskGroupViewModel;

    private void OnTaskClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.ActivateOrMinimize();
    }

    private void OnTaskMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            GetGroup(sender)?.StartNewInstance();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Window state (normal/minimized/maximized) is not observable through
    /// ManagedShell, so single-window commands are enabled when the menu opens.
    /// </summary>
    private void OnTaskContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not Button button ||
            button.DataContext is not TaskGroupViewModel group ||
            button.ContextMenu is null)
        {
            return;
        }

        foreach (object item in button.ContextMenu.Items)
        {
            if (item is not MenuItem menuItem)
            {
                continue;
            }

            switch (menuItem.Tag as string)
            {
                case "Restore":
                    menuItem.Visibility = group.IsSingleWindow ? Visibility.Visible : Visibility.Collapsed;
                    menuItem.IsEnabled = group.IsSingleWindow && group.CanRestore;
                    break;

                case "Minimize":
                    menuItem.IsEnabled = group.CanMinimize;
                    break;

                case "Maximize":
                    menuItem.Visibility = group.IsSingleWindow ? Visibility.Visible : Visibility.Collapsed;
                    menuItem.IsEnabled = group.IsSingleWindow && group.CanMaximize;
                    break;

                case "SingleWindowSeparator":
                    menuItem.Visibility = group.IsSingleWindow ? Visibility.Visible : Visibility.Collapsed;
                    break;

                case "NewInstance":
                    menuItem.IsEnabled = group.CanStartNewInstance;
                    break;
            }
        }
    }

    private void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.Restore();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.Minimize();
    }

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.Maximize();
    }

    private void OnNewInstanceClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.StartNewInstance();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.Close();
    }
}
