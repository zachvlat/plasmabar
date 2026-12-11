using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.WindowsTasks;

namespace PlasmaBar.Applets.TaskManager;

/// <summary>
/// Turns ManagedShell's live task collection into grouped, bindable task
/// buttons. ManagedShell filters windows by taskbar eligibility itself; we only
/// add application grouping and keep button identities stable.
/// </summary>
public sealed partial class TaskManagerViewModel : ObservableObject, IDisposable
{
    private const string GroupIdPrefix = "aumid:";
    private const string ExecutablePrefix = "exe:";
    private const string WindowPrefix = "hwnd:";

    private readonly Tasks _tasks;
    private readonly Dispatcher _dispatcher;
    private bool _disposed;
    private bool _rebuildQueued;

    public TaskManagerViewModel(Tasks tasks)
    {
        _tasks = tasks;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        if (_tasks.GroupedWindows is INotifyCollectionChanged changed)
        {
            changed.CollectionChanged += OnWindowsChanged;
        }

        Rebuild();
    }

    /// <summary>Task buttons in stable application-group order.</summary>
    public ObservableCollection<TaskGroupViewModel> Groups { get; } = new();

    private void OnWindowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        // Window add/remove events can arrive in bursts (app startup, alt-tab
        // churn). Coalesce them into one rebuild on the UI thread.
        if (_rebuildQueued)
        {
            return;
        }

        _rebuildQueued = true;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            _rebuildQueued = false;
            Rebuild();
        }), DispatcherPriority.DataBind);
    }

    private void Rebuild()
    {
        if (_disposed)
        {
            return;
        }

        var windows = new List<ApplicationWindow>();

        try
        {
            // GroupedWindows is a filtered view over ManagedShell's task list.
            // Enumerating it yields windows (not CollectionViewGroups), which is
            // exactly what we need to build our own AUMID/exe groups without
            // relying on ManagedShell's optional category provider.
            foreach (object item in _tasks.GroupedWindows)
            {
                if (item is ApplicationWindow window && window.ShowInTaskbar)
                {
                    windows.Add(window);
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not enumerate windows for the task manager.", ex);
            return;
        }

        var existing = Groups.ToDictionary(g => g.Key, StringComparer.OrdinalIgnoreCase);
        var desired = new List<TaskGroupViewModel>();

        foreach (IGrouping<string, ApplicationWindow> grouping in
                 windows.GroupBy(GetGroupingKey, StringComparer.OrdinalIgnoreCase))
        {
            List<ApplicationWindow> groupWindows = grouping.ToList();

            if (existing.Remove(grouping.Key, out TaskGroupViewModel? viewModel))
            {
                viewModel.ReplaceWindows(groupWindows);
            }
            else
            {
                viewModel = new TaskGroupViewModel(grouping.Key, groupWindows);
            }

            desired.Add(viewModel);
        }

        var desiredSet = new HashSet<TaskGroupViewModel>(desired);

        for (int i = Groups.Count - 1; i >= 0; i--)
        {
            if (!desiredSet.Contains(Groups[i]))
            {
                TaskGroupViewModel removed = Groups[i];
                Groups.RemoveAt(i);
                removed.Dispose();
            }
        }

        for (int i = 0; i < desired.Count; i++)
        {
            TaskGroupViewModel viewModel = desired[i];

            if (i >= Groups.Count)
            {
                Groups.Add(viewModel);
                continue;
            }

            if (ReferenceEquals(Groups[i], viewModel))
            {
                continue;
            }

            int currentIndex = Groups.IndexOf(viewModel);
            if (currentIndex < 0)
            {
                Groups.Insert(i, viewModel);
            }
            else
            {
                Groups.Move(currentIndex, i);
            }
        }

        FileLogger.Debug($"Task manager: {windows.Count} window(s) in {Groups.Count} group(s).");
    }

    private static string GetGroupingKey(ApplicationWindow window)
    {
        if (!string.IsNullOrWhiteSpace(window.AppUserModelID))
        {
            return GroupIdPrefix + window.AppUserModelID.ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(window.WinFileName))
        {
            return ExecutablePrefix + window.WinFileName.ToLowerInvariant();
        }

        return WindowPrefix + window.Handle.ToInt64();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_tasks.GroupedWindows is INotifyCollectionChanged changed)
        {
            changed.CollectionChanged -= OnWindowsChanged;
        }

        foreach (TaskGroupViewModel group in Groups)
        {
            group.Dispose();
        }

        Groups.Clear();
    }
}
