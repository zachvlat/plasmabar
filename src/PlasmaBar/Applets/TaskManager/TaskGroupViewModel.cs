using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.UWPInterop;
using ManagedShell.WindowsTasks;
using PlasmaBar.Session;
using PlasmaBar.Settings;

namespace PlasmaBar.Applets.TaskManager;

/// <summary>Visual state of a task button, derived from the windows in the group.</summary>
public enum TaskVisualState
{
    Inactive,
    Active,
    Flashing,
    Pinned
}

/// <summary>Progress an app reports for its task button, such as a download.</summary>
public enum TaskProgressKind
{
    None,
    Normal,
    Paused,
    Error,

    /// <summary>Working, without saying how far along it is.</summary>
    Indeterminate
}

/// <summary>
/// One task-button's worth of live state. A group holds every taskbar window
/// that belongs to the same application (matched by AppUserModelID first, then
/// by executable path), which is what makes icons-only grouping possible.
/// </summary>
public sealed partial class TaskGroupViewModel : ObservableObject, IDisposable
{
    private readonly List<ApplicationWindow> _windows = new();
    private bool _disposed;
    private ImageSource? _pinnedIcon;
    private bool _pinnedIconLoaded;

    public TaskGroupViewModel(
        string key,
        IEnumerable<ApplicationWindow> windows,
        PinnedTask? pinned = null)
    {
        Key = key;
        Update(windows, pinned);
    }

    /// <summary>Stable identity used to reuse a button while windows come and go.</summary>
    public string Key { get; }

    /// <summary>The pin backing this button, if it is pinned.</summary>
    public PinnedTask? Pinned { get; private set; }

    public bool IsPinned => Pinned is not null;

    public string? PinnedKey => Pinned?.Key;

    /// <summary>True while at least one live window belongs to this button.</summary>
    public bool HasWindows => _windows.Count > 0;

    [ObservableProperty]
    private string _pinMenuHeader = "Pin to Task Manager";

    [ObservableProperty]
    private string _displayName = string.Empty;

    [ObservableProperty]
    private string _contextHeader = string.Empty;

    [ObservableProperty]
    private string _toolTipText = string.Empty;

    [ObservableProperty]
    private string _closeMenuHeader = "Close";

    [ObservableProperty]
    private string _minimizeMenuHeader = "Minimize";

    [ObservableProperty]
    private ImageSource? _icon;

    /// <summary>The highest progress wins when several windows report it.</summary>
    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private TaskProgressKind _progressKind = TaskProgressKind.None;

    [ObservableProperty]
    private TaskVisualState _state = TaskVisualState.Inactive;

    [ObservableProperty]
    private int _windowCount;

    [ObservableProperty]
    private bool _hasMultipleWindows;

    [ObservableProperty]
    private bool _isSingleWindow = true;

    /// <summary>Live windows in this group, for hover previews.</summary>
    public IReadOnlyList<ApplicationWindow> Windows => _windows;

    /// <summary>
    /// Raised when the set of live window handles behind this button changes.
    /// A preview uses it to disappear when its target window closes.
    /// </summary>
    public event EventHandler? WindowsChanged;

    /// <summary>Window used for menu headers and single-window commands.</summary>
    public ApplicationWindow? PrimaryWindow => _windows.FirstOrDefault();

    /// <summary>Application name, independent of the current window title.</summary>
    [ObservableProperty]
    private string _appName = string.Empty;

    /// <summary>False while live windows exist; previews replace task tooltips.</summary>
    [ObservableProperty]
    private bool _showToolTip = true;

    public bool CanMinimize => _windows.Any(w => w.CanMinimize && w.ShowStyle != NativeMethods.WindowShowStyle.ShowMinimized);

    public bool CanRestore =>
        PrimaryWindow is { } window &&
        window.ShowStyle != NativeMethods.WindowShowStyle.ShowNormal;

    public bool CanMaximize =>
        PrimaryWindow is { } window &&
        window.ShowStyle != NativeMethods.WindowShowStyle.ShowMaximized &&
        (window.WindowStyles & (int)NativeMethods.WindowStyles.WS_MAXIMIZEBOX) != 0;

    public bool CanStartNewInstance
    {
        get
        {
            ApplicationWindow? window = PrimaryWindow;
            if (window is null)
            {
                return false;
            }

            return window.IsUWP
                ? !string.IsNullOrWhiteSpace(window.AppUserModelID)
                : !string.IsNullOrWhiteSpace(window.WinFileName);
        }
    }

    /// <summary>
    /// Replaces the windows and pin behind this button after the tasks view
    /// changes. The button itself is kept so its position and hover state stay
    /// stable.
    /// </summary>
    public void Update(IEnumerable<ApplicationWindow> windows, PinnedTask? pinned)
    {
        bool pinnedChanged =
            !string.Equals(Pinned?.Key, pinned?.Key, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Pinned?.LaunchTarget, pinned?.LaunchTarget, StringComparison.Ordinal);

        Pinned = pinned;

        if (pinnedChanged)
        {
            _pinnedIcon = null;
            _pinnedIconLoaded = false;
        }

        ReplaceWindows(windows);
    }

    public void ReplaceWindows(IEnumerable<ApplicationWindow> windows)
    {
        IntPtr[] previousHandles = _windows.Select(w => w.Handle).ToArray();

        foreach (ApplicationWindow window in _windows)
        {
            window.PropertyChanged -= OnWindowPropertyChanged;
        }

        _windows.Clear();
        _windows.AddRange(windows);

        foreach (ApplicationWindow window in _windows)
        {
            window.PropertyChanged += OnWindowPropertyChanged;
        }

        bool handlesChanged =
            previousHandles.Length != _windows.Count ||
            !previousHandles.SequenceEqual(_windows.Select(w => w.Handle));

        RefreshDisplayValues();

        if (handlesChanged)
        {
            WindowsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Left click. A pinned app that is not running is launched; a single window
    /// is activated, or minimized when it is already active. Groups cycle
    /// through their windows until Phase 5 adds previews.
    /// </summary>
    public void ActivateOrMinimize()
    {
        if (_windows.Count == 0)
        {
            Launch();
            return;
        }

        if (_windows.Count == 1)
        {
            ApplicationWindow window = _windows[0];
            bool isActive = window.State == ApplicationWindow.WindowState.Active ||
                            window.Handle == NativeMethods.GetForegroundWindow();

            if (isActive && window.CanMinimize)
            {
                FileLogger.Debug($"Task click: minimizing \"{window.Title}\".");
                window.Minimize();
            }
            else
            {
                FileLogger.Debug($"Task click: activating \"{window.Title}\".");
                window.BringToFront();
            }

            return;
        }

        IntPtr foreground = NativeMethods.GetForegroundWindow();

        ApplicationWindow? active = _windows.FirstOrDefault(
            w => w.State == ApplicationWindow.WindowState.Active || w.Handle == foreground);

        int nextIndex = active is null
            ? 0
            : (_windows.IndexOf(active) + 1) % _windows.Count;

        FileLogger.Debug(
            $"Task click: cycling \"{DisplayName}\" to \"{_windows[nextIndex].Title}\" " +
            $"({nextIndex + 1}/{_windows.Count}).");

        _windows[nextIndex].BringToFront();
    }

    public void Restore()
    {
        PrimaryWindow?.Restore();
    }

    /// <summary>Activates one specific window from the preview popup.</summary>
    public void ActivateWindow(ApplicationWindow window)
    {
        if (!_windows.Contains(window))
        {
            return;
        }

        FileLogger.Debug($"Preview: activating \"{window.Title}\".");
        window.BringToFront();
    }

    /// <summary>Closes one specific window from the preview popup.</summary>
    public void CloseWindow(ApplicationWindow window)
    {
        if (!_windows.Contains(window))
        {
            return;
        }

        FileLogger.Debug($"Preview: closing \"{window.Title}\".");
        window.Close();
    }

    public void Minimize()
    {
        foreach (ApplicationWindow window in _windows)
        {
            if (window.CanMinimize)
            {
                window.Minimize();
            }
        }
    }

    public void Maximize()
    {
        PrimaryWindow?.Maximize();
    }

    /// <summary>Closes every window in the group (a single window behaves the same).</summary>
    public void Close()
    {
        foreach (ApplicationWindow window in _windows.ToList())
        {
            window.Close();
        }
    }

    public bool CanEndTask => TaskEnder.FindProcesses(_windows.Select(w => w.Handle)).Count > 0;

    /// <summary>
    /// Ends the programs behind all windows in the group without asking them.
    /// Returns false when Windows did not allow it.
    /// </summary>
    public bool EndTask() => TaskEnder.End(TaskEnder.FindProcesses(_windows.Select(w => w.Handle)));

    /// <summary>Middle click / context menu: start another instance of the app.</summary>
    public void StartNewInstance()
    {
        ApplicationWindow? window = PrimaryWindow;
        if (window is null)
        {
            Launch();
            return;
        }

        string? target = window.IsUWP && !string.IsNullOrWhiteSpace(window.AppUserModelID)
            ? "appx:" + window.AppUserModelID
            : window.WinFileName;

        if (string.IsNullOrWhiteSpace(target))
        {
            FileLogger.Warn($"Could not start a new instance: no launch target for \"{window.Title}\".");
            return;
        }

        FileLogger.Debug($"Starting new instance of \"{DisplayName}\" via {target}.");
        if (!ShellHelper.StartProcess(target))
        {
            FileLogger.Warn($"Could not start a new instance of \"{DisplayName}\" via {target}.");
        }
    }

    /// <summary>Launches a pinned app that has no running windows.</summary>
    public void Launch()
    {
        PinnedTask? pinned = Pinned;
        if (pinned is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(pinned.LaunchTarget))
        {
            FileLogger.Debug($"Launching pinned \"{pinned.DisplayName}\" via {pinned.LaunchTarget}.");
            if (ShellHelper.StartProcess(pinned.LaunchTarget))
            {
                return;
            }
        }

        if (pinned.IsUwp &&
            !string.IsNullOrWhiteSpace(pinned.AppUserModelID) &&
            ShellHelper.ActivateApplication(pinned.AppUserModelID))
        {
            return;
        }

        FileLogger.Warn($"Could not launch pinned \"{pinned.DisplayName}\".");
    }

    private void OnWindowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(ApplicationWindow.State):
                RunOnUiThread(UpdateState);
                break;

            case nameof(ApplicationWindow.ProgressState):
            case nameof(ApplicationWindow.ProgressValue):
                RunOnUiThread(UpdateProgress);
                break;

            case nameof(ApplicationWindow.Title):
                RunOnUiThread(RefreshTextValues);
                break;

            case nameof(ApplicationWindow.Icon):
                RunOnUiThread(() => Icon = PrimaryWindow?.Icon ?? _pinnedIcon);
                break;
        }
    }

    private void RefreshDisplayValues()
    {
        WindowCount = _windows.Count;
        HasMultipleWindows = WindowCount > 1;
        IsSingleWindow = WindowCount == 1;

        CloseMenuHeader = HasMultipleWindows ? "Close all windows" : "Close";
        MinimizeMenuHeader = HasMultipleWindows ? "Minimize all windows" : "Minimize";

        PinMenuHeader = IsPinned ? "Unpin from Task Manager" : "Pin to Task Manager";
        RefreshTextValues();
        UpdateState();
        UpdateProgress();

        Icon = PrimaryWindow?.Icon ?? _pinnedIcon;
        EnsurePinnedIcon();
    }

    private void RefreshTextValues()
    {
        ApplicationWindow? window = PrimaryWindow;
        ShowToolTip = _windows.Count == 0;

        if (window is null)
        {
            string name = Pinned?.DisplayName ?? string.Empty;

            AppName = name;
            DisplayName = name;
            ContextHeader = name;
            ToolTipText = string.IsNullOrWhiteSpace(name)
                ? string.Empty
                : $"{name} (pinned)\nClick to launch";

            return;
        }

        string title = window.Title;
        string appName = window.WinFileDescription;

        if (string.IsNullOrWhiteSpace(appName))
        {
            appName = string.IsNullOrWhiteSpace(window.WinFileName)
                ? title
                : Path.GetFileNameWithoutExtension(window.WinFileName);
        }

        AppName = appName;
        DisplayName = HasMultipleWindows ? appName : title;
        ContextHeader = DisplayName;

        if (HasMultipleWindows)
        {
            IEnumerable<string> titles = _windows
                .Select(w => string.IsNullOrWhiteSpace(w.Title) ? w.ClassName : w.Title)
                .Where(t => !string.IsNullOrWhiteSpace(t));

            ToolTipText = $"{DisplayName} — {WindowCount} windows\n" + string.Join("\n", titles);
        }
        else
        {
            ToolTipText = title;
        }
    }

    private void UpdateProgress()
    {
        const double Complete = 65534;

        // Apps may report a value without ever setting a state.
        ApplicationWindow? window = _windows
            .Where(w => w.ProgressState != NativeMethods.TBPFLAG.TBPF_NOPROGRESS || w.ProgressValue > 0)
            .MaxBy(w => w.ProgressValue);

        ProgressKind = window?.ProgressState switch
        {
            null => TaskProgressKind.None,
            NativeMethods.TBPFLAG.TBPF_INDETERMINATE => TaskProgressKind.Indeterminate,
            NativeMethods.TBPFLAG.TBPF_ERROR => TaskProgressKind.Error,
            NativeMethods.TBPFLAG.TBPF_PAUSED => TaskProgressKind.Paused,
            _ => TaskProgressKind.Normal
        };
        Progress = ProgressKind == TaskProgressKind.Indeterminate
            ? 1
            : Math.Clamp((window?.ProgressValue ?? 0) / Complete, 0, 1);
    }

    private void UpdateState()
    {
        if (_windows.Count == 0)
        {
            State = TaskVisualState.Pinned;
            return;
        }

        if (_windows.Any(w => w.State == ApplicationWindow.WindowState.Flashing))
        {
            State = TaskVisualState.Flashing;
        }
        else if (_windows.Any(w => w.State == ApplicationWindow.WindowState.Active))
        {
            State = TaskVisualState.Active;
        }
        else
        {
            State = TaskVisualState.Inactive;
        }
    }

    /// <summary>
    /// Loads the icon for a pinned app while it is not running. done on a
    /// background thread because icon extraction touches the disk; the resulting
    /// image is frozen so it can cross threads safely.
    /// </summary>
    private void EnsurePinnedIcon()
    {
        if (_pinnedIconLoaded || Pinned is null || _windows.Count > 0)
        {
            return;
        }

        PinnedTask pinned = Pinned;
        _pinnedIconLoaded = true;

        _ = Task.Run(() => LoadPinnedIcon(pinned));
    }

    private void LoadPinnedIcon(PinnedTask pinned)
    {
        ImageSource? icon = null;

        try
        {
            if (pinned.IsUwp && !string.IsNullOrWhiteSpace(pinned.AppUserModelID))
            {
                icon = StoreAppHelper.AppList
                    .GetAppByAumid(pinned.AppUserModelID)?
                    .GetIconImageSource(IconSize.Large);
            }

            if (icon is null && !string.IsNullOrWhiteSpace(pinned.ExecutablePath))
            {
                icon = IconImageConverter.GetImageFromAssociatedIcon(
                    pinned.ExecutablePath, IconSize.Large);
            }

            if (icon is null && !pinned.IsUwp && !string.IsNullOrWhiteSpace(pinned.LaunchTarget))
            {
                icon = IconImageConverter.GetImageFromAssociatedIcon(
                    pinned.LaunchTarget, IconSize.Large);
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"Could not load the icon for pinned \"{pinned.DisplayName}\".", ex);
        }

        if (icon is null)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (Pinned?.Key != pinned.Key)
            {
                return;
            }

            _pinnedIcon = icon;

            if (_windows.Count == 0)
            {
                Icon = icon;
            }
        });
    }

    private static void RunOnUiThread(Action action)
    {
        Application? app = Application.Current;
        if (app is null || app.Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            app.Dispatcher.BeginInvoke(action, DispatcherPriority.DataBind);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (ApplicationWindow window in _windows)
        {
            window.PropertyChanged -= OnWindowPropertyChanged;
        }

        _windows.Clear();
        WindowsChanged?.Invoke(this, EventArgs.Empty);
    }
}
