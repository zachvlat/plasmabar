using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Enums;
using PlasmaBar.Interop;
using PlasmaBar.Panel;
using PlasmaBar.Settings;

namespace PlasmaBar.Desktop;

/// <summary>
/// The desktop of one monitor: wallpaper, icons (primary monitor only), menus and
/// file drops. It takes keyboard focus like any window but always stays at the back.
/// </summary>
public partial class DesktopWindow : Window
{
    private const string InternalDragFormat = "PlasmaBar.DesktopIcons";
    private const string DropEffectFormat = "Preferred DropEffect";
    private const double EdgeMargin = 8;

    // Our own menu entries sit above the range reserved for shell extensions.
    private const uint MenuPaste = (uint)CommonContextMenuItem.Paste;
    private const uint MenuRefresh = MenuPaste + 100;
    private const uint MenuDisplay = MenuPaste + 101;
    private const uint MenuPersonalize = MenuPaste + 102;

    private readonly DesktopViewModel _viewModel;
    private readonly AppBarScreen _screen;
    private readonly bool _showIcons;
    private DesktopIconViewModel? _pressed;
    private bool _selectOnlyPressedOnRelease;
    private Point? _pressPoint;
    private Point? _marqueeStart;
    private bool _allowClose;

    public DesktopWindow(DesktopViewModel viewModel, AppBarScreen screen, AppSettings settings)
    {
        _viewModel = viewModel;
        _screen = screen;
        _showIcons = screen.Primary;

        InitializeComponent();
        DataContext = viewModel;

        ApplySettings(settings);

        if (_showIcons)
        {
            IconList.SizeChanged += (_, e) => _viewModel.SetSize(e.NewSize.Width, e.NewSize.Height);
        }
        else
        {
            IconList.ItemsSource = null;
        }

        Root.PreviewMouseLeftButtonDown += OnLeftDown;
        Root.PreviewMouseMove += OnMouseMove;
        Root.PreviewMouseLeftButtonUp += OnLeftUp;
        Root.LostMouseCapture += (_, _) => EndMarquee();
        Root.PreviewMouseRightButtonDown += OnRightDown;
        Root.PreviewMouseRightButtonUp += OnRightUp;
        PreviewKeyDown += OnKeyDown;
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    public IntPtr Handle { get; private set; }

    /// <summary>Keeps icons clear of the panel.</summary>
    public void ApplySettings(AppSettings settings)
    {
        Thickness panel = PanelLayout.Reserved(settings);
        IconList.Margin = new Thickness(
            EdgeMargin + panel.Left,
            EdgeMargin + panel.Top,
            EdgeMargin + panel.Right,
            EdgeMargin + panel.Bottom);
    }

    private List<DesktopIconViewModel> Selected =>
        IconList.SelectedItems.Cast<DesktopIconViewModel>().ToList();

    private string[] SelectedFiles =>
        Selected.Where(i => !i.IsVirtual).Select(i => i.Path).ToArray();

    #region Window

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        Handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(Handle)!.AddHook(WndProc);

        // Hide the desktop from Alt+Tab.
        int style = NativeMethods.GetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE);
        _ = NativeMethods.SetWindowLong(
            Handle,
            NativeMethods.WindowLongFlags.GWL_EXSTYLE,
            style | (int)NativeMethods.ExtendedWindowStyles.WS_EX_TOOLWINDOW);

        // Twice, because Windows resizes the window when it first arrives on a
        // monitor with other scaling.
        for (int i = 0; i < 2; i++)
        {
            Win32.SetWindowPos(
                Handle,
                (IntPtr)NativeMethods.WindowZOrder.HWND_BOTTOM,
                _screen.Bounds.X,
                _screen.Bounds.Y,
                _screen.Bounds.Width,
                _screen.Bounds.Height,
                Win32.SWP_NOACTIVATE);
        }

        LoadWallpaper();
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Activation would raise the desktop above every other window.
        if (msg == (int)NativeMethods.WM.WINDOWPOSCHANGING)
        {
            var position = Marshal.PtrToStructure<WindowPos>(lParam);
            if ((position.Flags & Win32.SWP_NOZORDER) == 0)
            {
                position.InsertAfter = (IntPtr)NativeMethods.WindowZOrder.HWND_BOTTOM;
                Marshal.StructureToPtr(position, lParam, false);
            }
        }

        return IntPtr.Zero;
    }

    public async void LoadWallpaper()
    {
        Background = new SolidColorBrush(Wallpaper.GetBackgroundColor());

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Root.Background = await Task.Run(
            () => Wallpaper.Load(_screen.Bounds.Width, _screen.Bounds.Height, scale)) ?? Brushes.Transparent;
    }

    /// <summary>Closes the window; Alt+F4 on the desktop must not.</summary>
    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !_allowClose;
        base.OnClosing(e);
    }

    #endregion

    #region Selection and dragging

    private DesktopIconViewModel? IconFrom(object source)
    {
        var element = source as DependencyObject;
        while (element is not null and not ListBoxItem)
        {
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return (element as ListBoxItem)?.DataContext as DesktopIconViewModel;
    }

    private void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        DesktopIconViewModel? icon = IconFrom(e.OriginalSource);
        if (icon is { IsRenaming: true })
        {
            return;
        }

        // ListBox would start its own drag-to-select, so selection is done here.
        e.Handled = true;
        bool extend = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;

        if (icon is null)
        {
            IconList.Focus();
            if (!extend)
            {
                IconList.UnselectAll();
            }

            if (_showIcons)
            {
                _marqueeStart = e.GetPosition(Root);
                Root.CaptureMouse();
            }

            return;
        }

        if (e.ClickCount == 2)
        {
            _pressed = null;
            Open(icon);
            return;
        }

        bool wasSelected = IconList.SelectedItems.Contains(icon);
        _selectOnlyPressedOnRelease = wasSelected && !extend;

        if (extend && wasSelected)
        {
            IconList.SelectedItems.Remove(icon);
        }
        else if (!wasSelected)
        {
            if (!extend)
            {
                IconList.UnselectAll();
            }

            IconList.SelectedItems.Add(icon);
        }

        FocusIcon(icon);
        _pressed = icon;
        _pressPoint = e.GetPosition(IconList);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        if (_marqueeStart is { } start)
        {
            UpdateMarquee(new Rect(start, e.GetPosition(Root)));
            return;
        }

        if (_pressed is null || _pressPoint is not { } origin)
        {
            return;
        }

        Vector moved = e.GetPosition(IconList) - origin;
        if (Math.Abs(moved.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(moved.Y) >= SystemParameters.MinimumVerticalDragDistance)
        {
            _pressed = null;
            StartDrag();
        }
    }

    private void OnLeftUp(object sender, MouseButtonEventArgs e)
    {
        if (_marqueeStart is not null)
        {
            Root.ReleaseMouseCapture();
            return;
        }

        if (_pressed is { } icon && _selectOnlyPressedOnRelease)
        {
            IconList.UnselectAll();
            IconList.SelectedItems.Add(icon);
        }

        _pressed = null;
    }

    private void UpdateMarquee(Rect area)
    {
        Canvas.SetLeft(Marquee, area.X);
        Canvas.SetTop(Marquee, area.Y);
        Marquee.Width = area.Width;
        Marquee.Height = area.Height;
        Marquee.Visibility = Visibility.Visible;

        area.Offset(-IconList.Margin.Left, -IconList.Margin.Top);
        foreach (DesktopIconViewModel icon in _viewModel.Icons)
        {
            var bounds = new Rect(icon.X, icon.Y, DesktopViewModel.CellWidth, DesktopViewModel.CellHeight);
            bounds.Inflate(-8, -8);
            bool inside = area.IntersectsWith(bounds);

            if (inside && !IconList.SelectedItems.Contains(icon))
            {
                IconList.SelectedItems.Add(icon);
            }
            else if (!inside && Keyboard.Modifiers == ModifierKeys.None)
            {
                IconList.SelectedItems.Remove(icon);
            }
        }
    }

    private void EndMarquee()
    {
        _marqueeStart = null;
        Marquee.Visibility = Visibility.Collapsed;
    }

    private void FocusIcon(DesktopIconViewModel icon) =>
        (IconList.ItemContainerGenerator.ContainerFromItem(icon) as ListBoxItem)?.Focus();

    private void StartDrag()
    {
        var data = new DataObject();
        data.SetData(InternalDragFormat, true, false);

        string[] files = SelectedFiles;
        if (files.Length > 0)
        {
            data.SetData(DataFormats.FileDrop, files);
        }

        try
        {
            DragDrop.DoDragDrop(IconList, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        catch (COMException ex)
        {
            FileLogger.Warn("Desktop: the drag failed.", ex);
        }
    }

    #endregion

    #region Drops

    /// <summary>The folder or Recycle Bin under the pointer, unless it is being dragged itself.</summary>
    private DesktopIconViewModel? DropTarget(DragEventArgs e)
    {
        DesktopIconViewModel? icon = IconFrom(e.OriginalSource);
        bool dragged = e.Data.GetDataPresent(InternalDragFormat) && icon is not null && IconList.SelectedItems.Contains(icon);
        return icon is not null && !dragged && (icon.IsFolder || icon.IsRecycleBin) ? icon : null;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = GetEffect(e, DropTarget(e));
    }

    private DragDropEffects GetEffect(DragEventArgs e, DesktopIconViewModel? target)
    {
        if (target is null && _showIcons && e.Data.GetDataPresent(InternalDragFormat))
        {
            return DragDropEffects.Move;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files)
        {
            return DragDropEffects.None;
        }

        string destination = target is { IsFolder: true } ? target.Path : _viewModel.DirectoryPath;
        bool move = target is { IsRecycleBin: true } ||
                    (e.KeyStates & DragDropKeyStates.ShiftKey) != 0 ||
                    ((e.KeyStates & DragDropKeyStates.ControlKey) == 0 &&
                     string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase));

        DragDropEffects wanted = move ? DragDropEffects.Move : DragDropEffects.Copy;
        if ((e.AllowedEffects & wanted) != 0)
        {
            return wanted;
        }

        // Never turn a drop on the Recycle Bin into a copy.
        return target is { IsRecycleBin: true } ? DragDropEffects.None : e.AllowedEffects & DragDropEffects.Copy;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        DesktopIconViewModel? target = DropTarget(e);
        e.Effects = GetEffect(e, target);

        if (e.Effects == DragDropEffects.None)
        {
            return;
        }

        Point point = e.GetPosition(IconList);

        if (target is null && _showIcons && e.Data.GetDataPresent(InternalDragFormat))
        {
            DesktopCell from = _viewModel.CellAt(_pressPoint ?? point);
            DesktopCell to = _viewModel.CellAt(point);
            _viewModel.MoveIcons(Selected, to.Column - from.Column, to.Row - from.Row);
            return;
        }

        var files = (string[])e.Data.GetData(DataFormats.FileDrop);

        if (target is { IsRecycleBin: true })
        {
            FileTransfer.Delete(files, permanently: false);
            return;
        }

        if (target is null && _showIcons)
        {
            _viewModel.ReserveCells(
                files.Select(f => Path.Combine(_viewModel.DirectoryPath, Path.GetFileName(f))),
                _viewModel.CellAt(point));
        }

        FileTransfer.CopyOrMove(
            files,
            target?.Path ?? _viewModel.DirectoryPath,
            move: e.Effects == DragDropEffects.Move);
    }

    #endregion

    #region Keyboard and clipboard

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox)
        {
            return;
        }

        bool control = Keyboard.Modifiers == ModifierKeys.Control;
        List<DesktopIconViewModel> selected = Selected;

        switch (e.Key)
        {
            case Key.Enter when selected.Count > 0:
                selected.ForEach(Open);
                break;
            case Key.F2 when selected.Count > 0:
                selected[0].BeginRename();
                break;
            case Key.F5:
                _viewModel.Refresh();
                break;
            case Key.Delete:
                FileTransfer.Delete(SelectedFiles, permanently: Keyboard.Modifiers == ModifierKeys.Shift);
                break;
            case Key.Escape:
                IconList.UnselectAll();
                break;
            case Key.C when control:
                CopyToClipboard(DragDropEffects.Copy);
                break;
            case Key.X when control:
                CopyToClipboard(DragDropEffects.Move);
                break;
            case Key.V when control:
                Paste();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void CopyToClipboard(DragDropEffects effect)
    {
        string[] files = SelectedFiles;
        if (files.Length == 0)
        {
            return;
        }

        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, files);
        data.SetData(DropEffectFormat, new MemoryStream(BitConverter.GetBytes((int)effect)));

        try
        {
            Clipboard.SetDataObject(data, copy: true);
        }
        catch (COMException ex)
        {
            FileLogger.Warn("Desktop: another program is using the clipboard.", ex);
        }
    }

    private void Paste()
    {
        try
        {
            IDataObject? data = Clipboard.GetDataObject();
            if (data?.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files)
            {
                return;
            }

            bool move = data.GetData(DropEffectFormat) is MemoryStream { Length: >= 4 } effect &&
                        (BitConverter.ToInt32(effect.ToArray()) & (int)DragDropEffects.Move) != 0;

            FileTransfer.CopyOrMove(files, _viewModel.DirectoryPath, move);

            if (move)
            {
                Clipboard.Clear();
            }
        }
        catch (COMException ex)
        {
            FileLogger.Warn("Desktop: another program is using the clipboard.", ex);
        }
    }

    private static bool ClipboardHasFiles()
    {
        try
        {
            return Clipboard.ContainsFileDropList();
        }
        catch (COMException)
        {
            return false;
        }
    }

    #endregion

    #region Opening and menus

    private void Open(DesktopIconViewModel icon)
    {
        // Runs the item's default menu command, so shortcuts, folders and system
        // icons all open with whatever program the user registered for them.
        _ = new ShellItemContextMenu([icon.File], _viewModel.Folder, Handle, null, isInteractive: false);
    }

    private void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        DesktopIconViewModel? icon = IconFrom(e.OriginalSource);
        if (icon is { IsRenaming: true })
        {
            return;
        }

        e.Handled = true;

        if (icon is null)
        {
            IconList.Focus();
            IconList.UnselectAll();
        }
        else if (!IconList.SelectedItems.Contains(icon))
        {
            IconList.UnselectAll();
            IconList.SelectedItems.Add(icon);
        }

        if (icon is not null)
        {
            FocusIcon(icon);
        }
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        DesktopIconViewModel? icon = IconFrom(e.OriginalSource);
        if (icon is { IsRenaming: true })
        {
            return;
        }

        e.Handled = true;

        // The menu runs its own message loop; let this click finish first.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            // Without this, a click elsewhere would not dismiss the menu.
            _ = NativeMethods.SetForegroundWindow(Handle);

            if (icon is null)
            {
                ShowDesktopMenu();
            }
            else
            {
                ShowIconMenu(icon);
            }
        });
    }

    private void ShowIconMenu(DesktopIconViewModel clicked)
    {
        // The clicked icon leads: the shell builds the menu around the first item.
        ShellItem[] items = Selected
            .OrderByDescending(i => i == clicked)
            .Select(i => (ShellItem)i.File)
            .ToArray();

        _ = new ShellItemContextMenu(
            items,
            _viewModel.Folder,
            Handle,
            (command, _, _) =>
            {
                if (command != CommonContextMenuVerb.Rename)
                {
                    return false;
                }

                clicked.BeginRename();
                return true;
            },
            isInteractive: true,
            canRename: !clicked.IsVirtual,
            new ShellMenuCommandBuilder(),
            new ShellMenuCommandBuilder());
    }

    private void ShowDesktopMenu()
    {
        var menu = new ShellMenuCommandBuilder();
        menu.AddShellNewMenu();
        menu.AddSeparator();
        menu.AddCommand(new ShellMenuCommand
        {
            Label = "Paste",
            UID = MenuPaste,
            Flags = ClipboardHasFiles() ? MFT.BYCOMMAND : MFT.GRAYED
        });
        menu.AddCommand(new ShellMenuCommand { Label = "Refresh", UID = MenuRefresh });
        menu.AddSeparator();
        menu.AddCommand(new ShellMenuCommand { Label = "Display settings", UID = MenuDisplay });
        menu.AddCommand(new ShellMenuCommand { Label = "Change wallpaper", UID = MenuPersonalize });

        _ = new ShellFolderContextMenu(_viewModel.Folder, OnDesktopMenuCommand, menu);
    }

    private void OnDesktopMenuCommand(uint command, string path)
    {
        switch (command)
        {
            case MenuPaste:
                Paste();
                break;
            case MenuRefresh:
                _viewModel.Refresh();
                break;
            case MenuDisplay:
                ShellHelper.StartProcess("ms-settings:display");
                break;
            case MenuPersonalize:
                ShellHelper.StartProcess("ms-settings:personalization-background");
                break;
        }
    }

    #endregion

    #region Rename box

    private void OnRenameBoxVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is TextBox box)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                Activate();
                box.Focus();
                box.SelectAll();
            });
        }
    }

    private void OnRenameBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) ||
            (sender as FrameworkElement)?.DataContext is not DesktopIconViewModel icon)
        {
            return;
        }

        e.Handled = true;
        if (e.Key == Key.Enter)
        {
            CommitRename(icon);
        }
        else
        {
            icon.IsRenaming = false;
        }

        FocusIcon(icon);
    }

    private void OnRenameBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DesktopIconViewModel icon)
        {
            CommitRename(icon);
        }
    }

    private void CommitRename(DesktopIconViewModel icon)
    {
        if (!icon.IsRenaming)
        {
            return;
        }

        icon.IsRenaming = false;

        try
        {
            _viewModel.Rename(icon);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FileLogger.Warn($"Desktop: could not rename \"{icon.Path}\".", ex);
            MessageBox.Show(ex.Message, "Rename", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    #endregion

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Window;
        public IntPtr InsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Flags;
    }
}
