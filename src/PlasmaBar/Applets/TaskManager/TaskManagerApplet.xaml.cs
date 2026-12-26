using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PlasmaBar.Applets.TaskManager;

public partial class TaskManagerApplet : UserControl
{
    // Drag-to-reorder state. The threshold is checked in PreviewMouseMove so a
    // normal click still activates the task.
    private Button? _dragSource;
    private Point _dragStart;
    private bool _suppressClick;
    private readonly TaskPreviewController _preview = new();

    public TaskManagerApplet()
    {
        InitializeComponent();

        Unloaded += (_, _) => _preview.ClosePreview();
    }

    private static TaskGroupViewModel? GetGroup(object sender) =>
        (sender as FrameworkElement)?.DataContext as TaskGroupViewModel;

    private void OnTaskMouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Button button && GetGroup(button) is { } group)
        {
            _preview.TaskEntered(button, group);
        }
    }

    private void OnTaskMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Button button)
        {
            _preview.TaskLeft(button);
        }
    }

    private void OnTaskClick(object sender, RoutedEventArgs e)
    {
        bool wasOpen = _preview.IsOpen;
        _preview.TaskClicked();

        if (_suppressClick)
        {
            _suppressClick = false;
            return;
        }

        if (sender is Button button && GetGroup(button) is { HasMultipleWindows: true } group &&
            DataContext is TaskManagerViewModel { ClickShowsPreviews: true })
        {
            if (!wasOpen)
            {
                _preview.ShowNow(button, group);
            }

            return;
        }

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

    #region Drag reorder

    private void OnTaskMouseDown(object sender, MouseButtonEventArgs e)
    {
        _suppressClick = false;

        if (e.ChangedButton != MouseButton.Left || sender is not Button button)
        {
            _dragSource = null;
            return;
        }

        _dragSource = button;
        _dragStart = e.GetPosition(button);
    }

    private void OnTaskMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragSource is null)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragSource = null;
            return;
        }

        Point position = e.GetPosition(_dragSource);

        if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        Button source = _dragSource;
        _dragSource = null;

        if (source.DataContext is not TaskGroupViewModel group)
        {
            return;
        }

        _suppressClick = true;
        _preview.ClosePreview();
        DragDrop.DoDragDrop(
            source,
            new DataObject(typeof(TaskGroupViewModel), group),
            DragDropEffects.Move);
    }

    private void OnTaskDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(TaskGroupViewModel))
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTaskDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TaskGroupViewModel)) is not TaskGroupViewModel source ||
            (sender as FrameworkElement)?.DataContext is not TaskGroupViewModel target ||
            DataContext is not TaskManagerViewModel manager)
        {
            return;
        }

        manager.MoveGroup(source, target);
        e.Handled = true;
    }

    #endregion

    /// <summary>
    /// Window state (normal/minimized/maximized) is not observable through
    /// ManagedShell, so single-window commands are enabled when the menu opens.
    /// </summary>
    private void OnTaskContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _preview.ClosePreview();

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
                case "Launch":
                    menuItem.Visibility = group.HasWindows ? Visibility.Collapsed : Visibility.Visible;
                    break;

                case "WindowCommandsSeparator":
                    menuItem.Visibility = group.HasWindows ? Visibility.Visible : Visibility.Collapsed;
                    break;

                case "Restore":
                    menuItem.Visibility = group.HasWindows && group.IsSingleWindow
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                    menuItem.IsEnabled = group.CanRestore;
                    break;

                case "Minimize":
                    menuItem.Visibility = group.HasWindows ? Visibility.Visible : Visibility.Collapsed;
                    menuItem.IsEnabled = group.CanMinimize;
                    break;

                case "Maximize":
                    menuItem.Visibility = group.HasWindows && group.IsSingleWindow
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                    menuItem.IsEnabled = group.CanMaximize;
                    break;

                case "SingleWindowSeparator":
                    menuItem.Visibility = group.HasWindows && group.IsSingleWindow
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                    break;

                case "NewInstance":
                    menuItem.Visibility = group.HasWindows ? Visibility.Visible : Visibility.Collapsed;
                    menuItem.IsEnabled = group.CanStartNewInstance;
                    break;

                case "EndTask":
                    menuItem.Visibility = group.HasWindows ? Visibility.Visible : Visibility.Collapsed;
                    menuItem.IsEnabled = group.CanEndTask;
                    break;

                case "CloseSeparator":
                case "Close":
                    menuItem.Visibility = group.HasWindows ? Visibility.Visible : Visibility.Collapsed;
                    menuItem.IsEnabled = group.HasWindows;
                    break;
            }
        }
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        if (GetGroup(sender) is not { } group ||
            DataContext is not TaskManagerViewModel manager)
        {
            return;
        }

        if (group.IsPinned)
        {
            manager.Unpin(group);
        }
        else
        {
            manager.Pin(group);
        }
    }

    private void OnLaunchClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.Launch();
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

    private void OnEndTaskClick(object sender, RoutedEventArgs e)
    {
        if (GetGroup(sender) is { } group && !group.EndTask())
        {
            MessageBox.Show(
                $"Windows did not allow PlasmaBar to end \"{group.AppName}\". It may be running as administrator.\n\n" +
                "You can end it from Task Manager.",
                "End task",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        GetGroup(sender)?.Close();
    }
}
