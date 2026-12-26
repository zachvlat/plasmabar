using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using PlasmaBar.Interop;
using PlasmaBar.Panel;
using PlasmaBar.Session;
using PlasmaBar.Settings;

namespace PlasmaBar.Launcher;

/// <summary>
/// The application launcher. One window is reused for every monitor, so opening it
/// is instant. It closes when it loses focus.
/// </summary>
public partial class LauncherWindow : Window, IDisposable
{
    // Width and Height change with every move between monitors.
    private const double PreferredSize = 560;

    private readonly LauncherViewModel _viewModel;
    private readonly AppSettings _settings;
    private IntPtr _previousWindow;
    private bool _menuOpen;
    private bool _allowClose;

    public LauncherWindow(AppSettings settings)
    {
        _settings = settings;
        _viewModel = new LauncherViewModel(settings);
        InitializeComponent();
        DataContext = _viewModel;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>Opens the launcher above the panel on the given monitor, or closes it.</summary>
    public void Toggle(AppBarScreen screen)
    {
        if (IsVisible)
        {
            Dismiss();
            return;
        }

        _previousWindow = NativeMethods.GetForegroundWindow();
        _viewModel.Opening();

        IntPtr handle = new WindowInteropHelper(this).EnsureHandle();
        double scale = Win32.GetMonitorScale(screen.HMonitor);
        int width = (int)(PreferredSize * scale);
        int height = (int)(PreferredSize * scale);
        int panel = (int)(_settings.PanelHeight * scale);


        // Next to the launcher button, which is at the start of the panel.
        (int left, int top) = PanelLayout.Edge switch
        {
            AppBarEdge.Left => (screen.Bounds.Left + panel, screen.Bounds.Top),
            AppBarEdge.Right => (screen.Bounds.Right - panel - width, screen.Bounds.Top),
            AppBarEdge.Top => (screen.Bounds.Left, screen.Bounds.Top + panel),
            _ => (screen.Bounds.Left, Math.Max(screen.Bounds.Top, screen.Bounds.Bottom - panel - height))
        };

        // Moving to a monitor with other scaling makes Windows resize the window;
        // the second call then sets the intended size.
        for (int i = 0; i < 2; i++)
        {
            Win32.SetWindowPos(
                handle, IntPtr.Zero, left, top, width, height,
                Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        }

        Show();
        Activate();
        bool focused = NativeMethods.SetForegroundWindow(handle);
        SearchBox.Focus();
        FileLogger.Debug($"Launcher: opened on {screen.DeviceName}, focused={focused}.");
    }

    /// <summary>Hides the launcher and returns to the window the user came from.</summary>
    private void Dismiss()
    {
        // Only possible while the launcher still has the focus, so before hiding.
        if (IsActive)
        {
            _ = NativeMethods.SetForegroundWindow(_previousWindow);
        }

        Hide();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        // Our own menus are separate windows and take activation.
        if (!_menuOpen)
        {
            Hide();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Dismiss();
                break;
            case Key.Enter:
                Launch(_viewModel.Selected);
                break;
            case Key.Down:
                _viewModel.MoveSelection(1);
                break;
            case Key.Up:
                _viewModel.MoveSelection(-1);
                break;
            case Key.PageDown:
                _viewModel.MoveSelection(8);
                break;
            case Key.PageUp:
                _viewModel.MoveSelection(-8);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppList.SelectedItem is { } selected)
        {
            AppList.ScrollIntoView(selected);
        }
    }

    private void Launch(LauncherApp? app, bool asAdministrator = false)
    {
        if (app is not null)
        {
            Dismiss();
            LauncherViewModel.Launch(app, asAdministrator);
        }
    }

    private static LauncherApp? AppFrom(RoutedEventArgs e) =>
        (e.OriginalSource as FrameworkElement)?.DataContext as LauncherApp;

    private void OnAppClick(object sender, MouseButtonEventArgs e) => Launch(AppFrom(e));

    private void OnAppRightClick(object sender, MouseButtonEventArgs e)
    {
        if (AppFrom(e) is not { } app)
        {
            return;
        }

        e.Handled = true;
        OpenMenu(
            ("Open", () => Launch(app)),
            ("Run as administrator", () => Launch(app, asAdministrator: true)),
            (_viewModel.IsFavorite(app) ? "Remove from Favorites" : "Add to Favorites",
                () => _viewModel.ToggleFavorite(app)));
    }

    private void OnPowerClick(object sender, RoutedEventArgs e) => OpenMenu(
        ("Sleep", () => HideThen(SessionActions.Sleep)),
        ("Sign out", () => HideThen(SessionActions.SignOut)),
        ("Restart", () => HideThen(SessionActions.Restart)),
        ("Shut down", () => HideThen(SessionActions.ShutDown)));

    private void OnLockClick(object sender, RoutedEventArgs e) => HideThen(SessionActions.Lock);

    private void HideThen(Action action)
    {
        Dismiss();
        action();
    }

    private void OpenMenu(params (string Header, Action Action)[] entries)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        foreach ((string header, Action action) in entries)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            if (!IsActive)
            {
                Hide();
            }
        };
        menu.IsOpen = true;
    }

    private void OnFavoritesClick(object sender, RoutedEventArgs e) => ShowCategory(favorites: true);

    private void OnAllAppsClick(object sender, RoutedEventArgs e) => ShowCategory(favorites: false);

    private void ShowCategory(bool favorites)
    {
        _viewModel.Query = string.Empty;
        _viewModel.ShowFavorites = favorites;
        SearchBox.Focus();
    }

    private void OnPlaceClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LauncherPlace place)
        {
            HideThen(() => ShellHelper.StartProcess(place.Path));
        }
    }

    public void Dispose()
    {
        _allowClose = true;
        Close();
        _viewModel.Dispose();
    }
}
