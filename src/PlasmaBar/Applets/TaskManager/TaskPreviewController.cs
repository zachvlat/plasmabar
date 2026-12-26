using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.AppBar;
using PlasmaBar.Interop;
using PlasmaBar.Panel;

namespace PlasmaBar.Applets.TaskManager;

/// <summary>
/// Owns the single hover preview of one task applet. Opening is delayed 500 ms
/// after the pointer settles on a button; closing is delayed 300 ms after the
/// pointer leaves both the button and the preview. Pointer position is polled
/// while a preview is open because the DWM thumbnail is a child HWND, so WPF
/// never sees mouse events over the live thumbnail itself.
/// </summary>
public sealed class TaskPreviewController : IDisposable
{
    private const int OpenDelayMs = 500;
    private const int CloseDelayMs = 300;
    private const int PointerPollMs = 80;
    private const double Gap = 6;
    private const double SlideDistance = 8;
    private const int SlideDurationMs = 150;

    private readonly DispatcherTimer _openTimer;
    private readonly DispatcherTimer _closeTimer;
    private readonly DispatcherTimer _pointerTimer;
    private readonly Action _closeAction;

    private Button? _anchor;
    private TaskGroupViewModel? _group;
    private TaskPreviewWindow? _window;
    private TaskGroupViewModel? _windowGroup;
    private EventHandler? _slideHandler;
    private bool _pointerInside;
    private bool _disposed;

    public TaskPreviewController()
    {
        _closeAction = ClosePreview;

        _openTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(OpenDelayMs) };
        _openTimer.Tick += OnOpenTick;

        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(CloseDelayMs) };
        _closeTimer.Tick += OnCloseTick;

        _pointerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(PointerPollMs) };
        _pointerTimer.Tick += OnPointerTick;
    }

    public bool IsOpen => _window is not null;

    /// <summary>Pointer entered a task button; opens after the hover delay.</summary>
    public void TaskEntered(Button anchor, TaskGroupViewModel group)
    {
        if (_disposed)
        {
            return;
        }

        _openTimer.Stop();
        _closeTimer.Stop();

        _anchor = anchor;
        _group = group;

        if (!group.HasWindows)
        {
            // Pinned but not running: no windows to preview.
            ClosePreview();
            return;
        }

        if (_window is not null && ReferenceEquals(_window.ViewModel.Group, group))
        {
            // Already showing this group; keep it while the pointer is here.
            return;
        }

        _openTimer.Start();
    }

    /// <summary>Opens without the hover delay.</summary>
    public void ShowNow(Button anchor, TaskGroupViewModel group)
    {
        _openTimer.Stop();
        _anchor = anchor;
        _group = group;
        ShowPreview(anchor, group);
    }

    /// <summary>Pointer left a task button; the pointer poll decides when to close.</summary>
    public void TaskLeft(Button anchor)
    {
        if (!ReferenceEquals(_anchor, anchor))
        {
            return;
        }

        _openTimer.Stop();
        _anchor = null;
        _group = null;
    }

    /// <summary>A task button was clicked: the preview has served its purpose.</summary>
    public void TaskClicked() => ClosePreview();

    public void ClosePreview()
    {
        _openTimer.Stop();
        _closeTimer.Stop();
        _pointerTimer.Stop();
        StopSlide();

        TaskPreviewWindow? window = _window;

        if (window is null)
        {
            return;
        }

        _window = null;

        if (_windowGroup is not null)
        {
            _windowGroup.WindowsChanged -= OnGroupWindowsChanged;
            _windowGroup = null;
        }

        PopupCoordinator.Instance.Closed(_closeAction);

        window.CardActivated -= OnCardActivated;
        window.CardCloseRequested -= OnCardCloseRequested;
        window.Close();
    }

    private void OnOpenTick(object? sender, EventArgs e)
    {
        _openTimer.Stop();

        if (_anchor is null || _group is null || !_group.HasWindows)
        {
            return;
        }

        ShowPreview(_anchor, _group);
    }

    private void OnCloseTick(object? sender, EventArgs e)
    {
        _closeTimer.Stop();
        ClosePreview();
    }

    private void ShowPreview(Button anchor, TaskGroupViewModel group)
    {
        if (_window is not null)
        {
            ClosePreview();
        }

        try
        {
            ShowPreviewCore(anchor, group);
        }
        catch (Exception ex)
        {
            FileLogger.Error($"Preview: could not open the preview for \"{group.AppName}\".", ex);
            ClosePreview();
        }
    }

    private void ShowPreviewCore(Button anchor, TaskGroupViewModel group)
    {
        var viewModel = new TaskPreviewViewModel(group);
        var window = new TaskPreviewWindow(viewModel);

        window.CardActivated += OnCardActivated;
        window.CardCloseRequested += OnCardCloseRequested;

        group.WindowsChanged += OnGroupWindowsChanged;

        _window = window;
        _windowGroup = group;

        DpiScale dpi = VisualTreeHelper.GetDpi(anchor);
        Size desired = window.PreparePlacement();
        Placement placement = CalculatePlacement(anchor, desired, dpi);

        // Create the HWND so the window can be positioned before it is shown.
        _ = new WindowInteropHelper(window).EnsureHandle();
        window.Place(placement.X, placement.Y, placement.Width, placement.Height);
        window.Show();
        window.Place(placement.X, placement.Y, placement.Width, placement.Height);

        Win32.Rect actual = Win32.GetWindowBounds(window.Hwnd);

        FileLogger.Debug(
            $"Preview: placement {placement.X},{placement.Y} {placement.Width}x{placement.Height} " +
            $"actual {actual.Left},{actual.Top} {actual.Width}x{actual.Height} " +
            $"desired {desired.Width}x{desired.Height} dpi {dpi.DpiScaleX}x{dpi.DpiScaleY}.");

        StartSlide(window, placement, placement.Y + (int)Math.Round(SlideDistance * dpi.DpiScaleY));

        _pointerInside = false;
        _pointerTimer.Start();

        PopupCoordinator.Instance.Opened(_closeAction, GetPreviewBounds, GetAnchorBounds);

        FileLogger.Debug(
            $"Preview: showing {viewModel.Cards.Count} thumbnail(s) for \"{group.AppName}\".");
    }

    private void StartSlide(TaskPreviewWindow window, Placement placement, int fromY)
    {
        StopSlide();

        DateTime started = DateTime.UtcNow;

        EventHandler handler = null!;
        handler = (_, _) =>
        {
            if (!ReferenceEquals(_window, window))
            {
                StopSlide();
                return;
            }

            double progress = (DateTime.UtcNow - started).TotalMilliseconds / SlideDurationMs;

            if (progress >= 1)
            {
                StopSlide();
                window.Place(placement.X, placement.Y, placement.Width, placement.Height);
                return;
            }

            double eased = 1 - Math.Pow(1 - progress, 2);
            int y = (int)Math.Round(fromY + (placement.Y - fromY) * eased);

            window.Place(placement.X, y, placement.Width, placement.Height);
        };

        _slideHandler = handler;
        CompositionTarget.Rendering += handler;
    }

    private void StopSlide()
    {
        if (_slideHandler is null)
        {
            return;
        }

        CompositionTarget.Rendering -= _slideHandler;
        _slideHandler = null;
    }

    private void OnPointerTick(object? sender, EventArgs e)
    {
        TaskPreviewWindow? window = _window;

        if (window is null)
        {
            _pointerTimer.Stop();
            return;
        }

        if (!Win32.GetCursorPos(out Win32.Point cursor))
        {
            return;
        }

        if (IsInside(window.Hwnd, cursor))
        {
            _closeTimer.Stop();

            if (!_pointerInside)
            {
                _pointerInside = true;
                window.SetPointerInside(true);
            }

            return;
        }

        if (_pointerInside)
        {
            _pointerInside = false;
            window.SetPointerInside(false);
        }

        if (_anchor is { IsVisible: true } anchor && IsInside(anchor, cursor))
        {
            _closeTimer.Stop();
            return;
        }

        if (!_closeTimer.IsEnabled)
        {
            _closeTimer.Start();
        }
    }

    private void OnGroupWindowsChanged(object? sender, EventArgs e)
    {
        Application? app = Application.Current;

        if (app is null)
        {
            return;
        }

        if (app.Dispatcher.CheckAccess())
        {
            ClosePreview();
        }
        else
        {
            app.Dispatcher.BeginInvoke(new Action(ClosePreview), DispatcherPriority.Background);
        }
    }

    private void OnCardActivated(PreviewCardViewModel card)
    {
        TaskGroupViewModel? group = _window?.ViewModel.Group;

        ClosePreview();
        group?.ActivateWindow(card.Window);
    }

    private void OnCardCloseRequested(PreviewCardViewModel card)
    {
        TaskGroupViewModel? group = _window?.ViewModel.Group;
        group?.CloseWindow(card.Window);
    }

    private Rect GetPreviewBounds()
    {
        TaskPreviewWindow? window = _window;

        if (window is null)
        {
            return Rect.Empty;
        }

        Win32.Rect rect = Win32.GetWindowBounds(window.Hwnd);

        return rect.Width > 0 && rect.Height > 0
            ? new Rect(rect.Left, rect.Top, rect.Width, rect.Height)
            : Rect.Empty;
    }

    private Rect GetAnchorBounds()
    {
        return _anchor is null
            ? Rect.Empty
            : PopupCoordinator.GetElementBounds(_anchor);
    }

    private static bool IsInside(IntPtr hwnd, Win32.Point point)
    {
        Win32.Rect rect = Win32.GetWindowBounds(hwnd);
        return rect.Width > 0 && rect.Height > 0 && rect.Contains(point.X, point.Y);
    }

    private static bool IsInside(FrameworkElement element, Win32.Point point)
    {
        Rect rect = PopupCoordinator.GetElementBounds(element);
        return !rect.IsEmpty && rect.Contains(point.X, point.Y);
    }

    private static Placement CalculatePlacement(Button anchor, Size desired, DpiScale dpi)
    {
        Point origin = anchor.PointToScreen(new Point(0, 0));

        var anchorRect = new Rect(
            origin.X,
            origin.Y,
            anchor.ActualWidth * dpi.DpiScaleX,
            anchor.ActualHeight * dpi.DpiScaleY);

        int width = (int)Math.Ceiling(desired.Width * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(desired.Height * dpi.DpiScaleY);
        int gap = (int)Math.Round(Gap * dpi.DpiScaleY);

        IntPtr panelHwnd = (PresentationSource.FromVisual(anchor) as HwndSource)?.Handle ?? IntPtr.Zero;
        Win32.Rect workRect = Win32.GetMonitorWorkArea(panelHwnd);

        var work = workRect.Width > 0
            ? new Rect(workRect.Left, workRect.Top, workRect.Width, workRect.Height)
            : new Rect(0, 0, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

        int x = (int)Math.Round(anchorRect.Left + (anchorRect.Width - width) / 2.0);

        // The panel normally sits at the bottom, so open above the button. If
        // the button is in the top half of the monitor, open below it instead.
        bool openBelow = anchorRect.Top < work.Top + work.Height / 2;
        int y = openBelow
            ? (int)Math.Round(anchorRect.Bottom + gap)
            : (int)Math.Round(anchorRect.Top - height - gap);

        if (PanelLayout.IsVertical)
        {
            x = (int)Math.Round(PanelLayout.Edge == AppBarEdge.Left
                ? anchorRect.Right + gap
                : anchorRect.Left - width - gap);
            y = (int)Math.Round(anchorRect.Top + (anchorRect.Height - height) / 2);
        }

        if (x + width > work.Right)
        {
            x = (int)Math.Round(work.Right - width);
        }

        if (x < work.Left)
        {
            x = (int)Math.Round(work.Left);
        }

        if (y + height > work.Bottom)
        {
            y = (int)Math.Round(work.Bottom - height);
        }

        if (y < work.Top)
        {
            y = (int)Math.Round(work.Top);
        }

        return new Placement(x, y, width, height);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClosePreview();
        _openTimer.Tick -= OnOpenTick;
        _closeTimer.Tick -= OnCloseTick;
        _pointerTimer.Tick -= OnPointerTick;
    }

    private readonly record struct Placement(int X, int Y, int Width, int Height);
}
