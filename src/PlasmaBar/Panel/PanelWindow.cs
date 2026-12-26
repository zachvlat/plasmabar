using System.Windows;
using System.Windows.Controls;
using ManagedShell.AppBar;
using ManagedShell.Interop;

namespace PlasmaBar.Panel;

/// <summary>
/// The shell panel itself. Position, work-area reservation, full-screen handling
/// and multi-DPI plumbing come from ManagedShell's AppBarWindow. The visual tree
/// lives in PanelRoot.xaml and is swapped for a richer layout in later phases.
/// </summary>
public class PanelWindow : AppBarWindow
{
    public PanelWindow(
        AppBarManager appBarManager,
        ExplorerHelper explorerHelper,
        FullScreenHelper fullScreenHelper,
        AppBarScreen screen,
        AppBarEdge edge,
        double height,
        PanelViewModel viewModel)
        : base(appBarManager, explorerHelper, fullScreenHelper, screen, edge, AppBarMode.Normal, height)
    {
        var root = new PanelRoot();
        root.ExitRequested += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        root.TaskManagerRequested += (_, _) => TaskManagerRequested?.Invoke(this, EventArgs.Empty);
        root.SettingsRequested += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        Content = root;
        Name = "PlasmaBarPanel";
        ShowActivated = false;
        DataContext = viewModel;
    }

    /// <summary>Raised when the user chooses "Exit PlasmaBar" from the panel menu.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>Raised when the user chooses "Task Manager" from the panel menu.</summary>
    public event EventHandler? TaskManagerRequested;

    /// <summary>Raised when the user chooses "Settings" from the panel menu.</summary>
    public event EventHandler? SettingsRequested;

    protected override void OnSourceInitialized(object sender, EventArgs e)
    {
        base.OnSourceInitialized(sender, e);

        // A taskbar must not steal activation from the active app. Without this,
        // clicking an already-active task switches focus to the panel first, so
        // the "click again to minimize" check never sees the window as active.
        int exStyle = NativeMethods.GetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE);
        _ = NativeMethods.SetWindowLong(
            Handle,
            NativeMethods.WindowLongFlags.GWL_EXSTYLE,
            exStyle | (int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE);

        // Context menus are separate windows. Give the panel foreground when one
        // opens so click-outside and Esc dismissal work with WS_EX_NOACTIVATE.
        AddHandler(
            ContextMenuService.ContextMenuOpeningEvent,
            new ContextMenuEventHandler(OnContextMenuOpening),
            handledEventsToo: true);
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)NativeMethods.WM.MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _ = NativeMethods.SetForegroundWindow(Handle);
    }
}
