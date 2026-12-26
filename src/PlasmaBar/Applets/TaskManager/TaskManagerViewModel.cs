using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.WindowsTasks;
using PlasmaBar.Panel;
using PlasmaBar.Settings;

namespace PlasmaBar.Applets.TaskManager;

/// <summary>
/// Turns ManagedShell's live task collection into grouped, bindable task
/// buttons. ManagedShell filters windows by taskbar eligibility itself; we add
/// application grouping, pinned launchers and a persisted left-to-right order.
/// </summary>
public sealed partial class TaskManagerViewModel : ObservableObject, IDisposable
{
    private const string GroupIdPrefix = "aumid:";
    private const string ExecutablePrefix = "exe:";
    private const string WindowPrefix = "hwnd:";

    private readonly Tasks _tasks;
    private readonly AppSettings _settings;
    private readonly IntPtr? _monitor;
    private readonly Dispatcher _dispatcher;
    private bool _disposed;
    private bool _rebuildQueued;

    /// <param name="monitor">Show only the windows on this monitor; null shows all.</param>
    public TaskManagerViewModel(Tasks tasks, AppSettings settings, IntPtr? monitor)
    {
        _monitor = monitor;
        _tasks = tasks;
        _settings = settings;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        if (_tasks.GroupedWindows is INotifyCollectionChanged changed)
        {
            changed.CollectionChanged += OnWindowsChanged;
        }

        Rebuild();
    }

    /// <summary>Pins or the button order changed and other panels should follow.</summary>
    public event Action<TaskManagerViewModel>? Saved;

    [ObservableProperty]
    private bool _showLabels;

    public bool ClickShowsPreviews => _settings.GroupClick == GroupClick.Previews;

    /// <summary>Task buttons in persisted visual order.</summary>
    public ObservableCollection<TaskGroupViewModel> Groups { get; } = new();

    private void OnWindowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

    public void QueueRebuild()
    {
        ShowLabels = _settings.TaskLabels && !PanelLayout.IsVertical;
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
                if (item is ApplicationWindow window && window.ShowInTaskbar &&
                    (_monitor is null || window.HMonitor == _monitor))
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

        var windowsByKey = new Dictionary<string, List<ApplicationWindow>>(
            StringComparer.OrdinalIgnoreCase);

        foreach (IGrouping<string, ApplicationWindow> grouping in
                 windows.GroupBy(GetButtonKey, StringComparer.OrdinalIgnoreCase))
        {
            windowsByKey[grouping.Key] = grouping.ToList();
        }

        var existing = Groups.ToDictionary(g => g.Key, StringComparer.OrdinalIgnoreCase);
        var desired = new List<TaskGroupViewModel>();

        // Pinned buttons first (they also keep their persisted order below).
        var pinnedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (PinnedTask pin in _settings.PinnedTasks)
        {
            if (!pinnedKeys.Add(pin.Key))
            {
                continue;
            }

            string matchKey = pin.Key;
            List<ApplicationWindow>? match = null;

            if (windowsByKey.TryGetValue(pin.Key, out List<ApplicationWindow>? direct))
            {
                match = direct;
            }
            else if (!_settings.GroupTasks)
            {
                // The pin stands for the first window; the others get their own button.
                KeyValuePair<string, List<ApplicationWindow>> first = windowsByKey.FirstOrDefault(
                    p => GetAppKey(p.Value[0]).Equals(pin.Key, StringComparison.OrdinalIgnoreCase) || PinMatches(pin, p.Value));
                matchKey = first.Key ?? pin.Key;
                match = first.Value;
            }
            else
            {
                foreach (KeyValuePair<string, List<ApplicationWindow>> pair in windowsByKey)
                {
                    if (!PinMatches(pin, pair.Value))
                    {
                        continue;
                    }

                    matchKey = pair.Key;
                    match = pair.Value;
                    break;
                }
            }

            if (match is not null)
            {
                windowsByKey.Remove(matchKey);
            }

            desired.Add(GetOrCreate(matchKey, match ?? new List<ApplicationWindow>(), pin));
        }

        // Running apps that are not pinned follow as buttons of their own.
        foreach (KeyValuePair<string, List<ApplicationWindow>> pair in windowsByKey)
        {
            desired.Add(GetOrCreate(pair.Key, pair.Value, null));
        }

        // Apply the persisted order; keys that were never ordered keep their
        // relative position after the ordered ones.
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _settings.TaskOrder.Count; i++)
        {
            order.TryAdd(_settings.TaskOrder[i], i);
        }

        desired = desired
            .OrderBy(g => order.TryGetValue(OrderKey(g), out int index) ? index : int.MaxValue)
            .ToList();

        TaskGroupViewModel GetOrCreate(
            string key,
            List<ApplicationWindow> groupWindows,
            PinnedTask? pin)
        {
            if (existing.Remove(key, out TaskGroupViewModel? viewModel))
            {
                viewModel.Update(groupWindows, pin);
                return viewModel;
            }

            return new TaskGroupViewModel(key, groupWindows, pin);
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

        FileLogger.Debug(
            $"Task manager: {windows.Count} window(s) in {Groups.Count} group(s), " +
            $"{_settings.PinnedTasks.Count} pinned.");
    }

    /// <summary>Pins the running application behind a task button.</summary>
    public void Pin(TaskGroupViewModel group)
    {
        if (group.IsPinned || group.PrimaryWindow is not { } window)
        {
            return;
        }

        string launchTarget = window.IsUWP && !string.IsNullOrWhiteSpace(window.AppUserModelID)
            ? "appx:" + window.AppUserModelID
            : window.WinFileName;

        if (string.IsNullOrWhiteSpace(launchTarget))
        {
            FileLogger.Warn($"Cannot pin \"{window.Title}\": the app has no launch target.");
            return;
        }

        var pinned = new PinnedTask
        {
            Key = GetAppKey(window),
            DisplayName = GetAppName(window),
            LaunchTarget = launchTarget,
            AppUserModelID = string.IsNullOrWhiteSpace(window.AppUserModelID)
                ? null
                : window.AppUserModelID,
            ExecutablePath = string.IsNullOrWhiteSpace(window.WinFileName)
                ? null
                : window.WinFileName,
            IsUwp = window.IsUWP
        };

        _settings.PinnedTasks.RemoveAll(
            p => string.Equals(p.Key, pinned.Key, StringComparison.OrdinalIgnoreCase));
        _settings.PinnedTasks.Add(pinned);

        // Keep the button where it is instead of jumping to the end.
        SaveOrder(Groups.Select(g => g == group ? pinned.Key : OrderKey(g)));

        FileLogger.Info($"Pinned \"{pinned.DisplayName}\" ({pinned.Key}).");
        SaveSettings();
        Rebuild();
    }

    /// <summary>Removes the pin. A running app stays as an ordinary task button.</summary>
    public void Unpin(TaskGroupViewModel group)
    {
        if (!group.IsPinned)
        {
            return;
        }

        string pinnedKey = group.PinnedKey ?? group.Key;
        int removed = _settings.PinnedTasks.RemoveAll(
            p => string.Equals(p.Key, pinnedKey, StringComparison.OrdinalIgnoreCase));

        if (removed == 0)
        {
            return;
        }

        // Keep the visual position for a running app; drop the slot entirely
        // when the button disappears with its pin.
        SaveOrder(Groups
            .Where(g => g != group || group.HasWindows)
            .Select(g => g == group ? g.Key : OrderKey(g)));

        FileLogger.Info($"Unpinned \"{group.DisplayName}\" ({pinnedKey}).");
        SaveSettings();
        Rebuild();
    }

    /// <summary>Moves a task button to the target button's position, then saves.</summary>
    public void MoveGroup(TaskGroupViewModel source, TaskGroupViewModel target)
    {
        int from = Groups.IndexOf(source);
        int to = Groups.IndexOf(target);

        if (from < 0 || to < 0 || from == to)
        {
            return;
        }

        Groups.Move(from, to);
        SaveOrder(Groups.Select(OrderKey));
        SaveSettings();

        FileLogger.Debug($"Task manager: moved \"{source.DisplayName}\" to index {to}.");
    }

    private void SaveSettings()
    {
        SettingsService.Save(_settings);
        Saved?.Invoke(this);
    }

    /// <summary>Keeps the entries of buttons that only other panels show.</summary>
    private void SaveOrder(IEnumerable<string> visible)
    {
        var order = visible.ToList();
        order.AddRange(_settings.TaskOrder.Except(order, StringComparer.OrdinalIgnoreCase).ToList());
        _settings.TaskOrder = order;
    }

    /// <summary>A pin keeps its place whether or not its app is running.</summary>
    private static string OrderKey(TaskGroupViewModel group) => group.PinnedKey ?? group.Key;

    private static bool PinMatches(PinnedTask pin, List<ApplicationWindow> windows)
    {
        foreach (ApplicationWindow window in windows)
        {
            if (!string.IsNullOrWhiteSpace(pin.AppUserModelID) &&
                string.Equals(pin.AppUserModelID, window.AppUserModelID,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(pin.ExecutablePath) &&
                string.Equals(pin.ExecutablePath, window.WinFileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetAppName(ApplicationWindow window)
    {
        if (!string.IsNullOrWhiteSpace(window.WinFileDescription))
        {
            return window.WinFileDescription;
        }

        if (!string.IsNullOrWhiteSpace(window.WinFileName))
        {
            return Path.GetFileNameWithoutExtension(window.WinFileName);
        }

        return string.IsNullOrWhiteSpace(window.Title) ? "Application" : window.Title;
    }

    private string GetButtonKey(ApplicationWindow window) =>
        _settings.GroupTasks ? GetAppKey(window) : WindowPrefix + window.Handle.ToInt64();

    private static string GetAppKey(ApplicationWindow window)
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
