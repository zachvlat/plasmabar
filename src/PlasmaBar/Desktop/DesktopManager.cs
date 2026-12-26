using System.Windows;
using System.Windows.Threading;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using Microsoft.Win32;
using PlasmaBar.Settings;

namespace PlasmaBar.Desktop;

/// <summary>
/// Owns one desktop window per monitor while PlasmaBar is the shell. Icons live on
/// the primary monitor; every monitor has the wallpaper, menu and file drops.
/// </summary>
public sealed class DesktopManager : IDisposable
{
    private readonly AppSettings _settings;
    private readonly DesktopViewModel _viewModel;
    private readonly List<DesktopWindow> _windows = new();
    private readonly DispatcherTimer _displayTimer;

    public DesktopManager(AppSettings settings)
    {
        _settings = settings;
        _viewModel = new DesktopViewModel(settings);

        // One monitor change raises several events.
        _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _displayTimer.Tick += (_, _) =>
        {
            _displayTimer.Stop();
            FileLogger.Info("Desktop: display layout changed; rebuilding.");
            CloseWindows();
            ShowWindows();
        };

        ShowWindows();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void ApplySettings() => _windows.ForEach(w => w.ApplySettings(_settings));

    private void ShowWindows()
    {
        foreach (AppBarScreen screen in AppBarScreen.FromAllScreens())
        {
            var window = new DesktopWindow(_viewModel, screen, _settings);
            window.Show();
            _windows.Add(window);

            if (screen.Primary && NativeMethods.SetShellWindow(window.Handle) == 0)
            {
                FileLogger.Warn("Another program already registered the shell window.");
            }
        }

        FileLogger.Info($"Desktop shown on {_windows.Count} monitor(s).");
    }

    private void CloseWindows()
    {
        foreach (DesktopWindow window in _windows)
        {
            window.ForceClose();
        }

        _windows.Clear();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _displayTimer.Stop();
            _displayTimer.Start();
        });

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.Desktop)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => _windows.ForEach(w => w.LoadWallpaper()));
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _displayTimer.Stop();
        CloseWindows();
        _viewModel.Dispose();
    }
}
