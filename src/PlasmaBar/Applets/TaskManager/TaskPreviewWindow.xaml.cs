using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.Interop;
using PlasmaBar.Interop;

namespace PlasmaBar.Applets.TaskManager;

/// <summary>
/// Card container that exposes itself to UI Automation. A plain
/// <see cref="ContentControl"/> has no automation peer, so the preview cards
/// would be invisible to accessibility and UI tests.
/// </summary>
public sealed class PreviewCard : ContentControl
{
    protected override AutomationPeer OnCreateAutomationPeer() =>
        new FrameworkElementAutomationPeer(this);
}

/// <summary>
/// A borderless, non-activating window that shows live DWM thumbnails above a
/// task button. It is a real window rather than a WPF Popup because a Popup
/// uses a layered window, and layered windows cannot own the top-level thumbnail
/// popups required by <c>DwmRegisterThumbnail</c>.
/// </summary>
public partial class TaskPreviewWindow : Window
{
    private HwndSource? _source;

    public TaskPreviewWindow(TaskPreviewViewModel viewModel)
    {
        InitializeComponent();

        DataContext = viewModel;

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    public TaskPreviewViewModel ViewModel => (TaskPreviewViewModel)DataContext;

    /// <summary>Raised when a card is clicked; the controller activates it.</summary>
    public event Action<PreviewCardViewModel>? CardActivated;

    /// <summary>Raised when a card's close button is clicked.</summary>
    public event Action<PreviewCardViewModel>? CardCloseRequested;

    public IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    /// <summary>
    /// Shows the window off-screen once to measure its real content. An
    /// ItemsControl does not generate its item containers before the window has
    /// a presentation source, so measuring the visual tree directly reports a
    /// tiny size. The window is then sized explicitly and can be positioned
    /// before the first on-screen frame.
    /// </summary>
    public Size PreparePlacement()
    {
        // Cap the width for groups with many windows; the ScrollViewer takes over.
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 760;

        Left = -20000;
        Top = -20000;
        Show();
        UpdateLayout();

        var size = new Size(ActualWidth, ActualHeight);

        SizeToContent = SizeToContent.Manual;
        Width = size.Width;
        Height = size.Height;

        return size;
    }

    /// <summary>Positions the window in physical screen pixels.</summary>
    public void Place(int x, int y, int width, int height)
    {
        IntPtr hwnd = Hwnd;

        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        _ = Win32.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            x,
            y,
            width,
            height,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);

        SyncThumbnails();
    }

    /// <summary>
    /// Keeps the borderless thumbnail popups aligned with their WPF slots after
    /// the preview window moves (it slides into place while opening).
    /// </summary>
    public void SyncThumbnails()
    {
        foreach (ThumbnailHost host in FindVisualChildren<ThumbnailHost>(RootBorder))
        {
            host.SyncPlacement();
        }
    }

    /// <summary>Shows or hides every close button while the pointer is inside.</summary>
    public void SetPointerInside(bool inside)
    {
        double target = inside ? 1 : 0;

        foreach (Button button in FindVisualChildren<Button>(RootBorder))
        {
            if (!string.Equals(button.Tag as string, "close", StringComparison.Ordinal))
            {
                continue;
            }

            button.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(target, TimeSpan.FromMilliseconds(100))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                });
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        IntPtr hwnd = Hwnd;

        // Match the panel: a preview must never take activation away from the
        // window the user is currently working in.
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.WindowLongFlags.GWL_EXSTYLE);
        _ = NativeMethods.SetWindowLong(
            hwnd,
            NativeMethods.WindowLongFlags.GWL_EXSTYLE,
            exStyle |
            (int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE |
            (int)NativeMethods.ExtendedWindowStyles.WS_EX_TOOLWINDOW);

        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);

        DwmApi.TrySetRoundedCorners(hwnd);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)NativeMethods.WM.MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }

        return IntPtr.Zero;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // DataTemplate containers exist by the time Loaded runs. Sync first so
        // the thumbnail popups appear at their final position, then animate on
        // the next layout pass so every ThumbnailHost has created its HWND.
        SyncThumbnails();
        Dispatcher.BeginInvoke(new Action(AnimateThumbnails), DispatcherPriority.Loaded);
    }

    private void AnimateThumbnails()
    {
        foreach (ThumbnailHost host in FindVisualChildren<ThumbnailHost>(RootBorder))
        {
            host.ThumbnailOpacity = 0;
            host.BeginAnimation(
                ThumbnailHost.ThumbnailOpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                });
        }
    }

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            // The close button has its own Click handler.
            return;
        }

        e.Handled = true;
        ActivateCard(sender);
    }

    private void OnThumbnailClick(object? sender, EventArgs e)
    {
        ActivateCard(sender);
    }

    private void ActivateCard(object? sender)
    {
        if (sender is FrameworkElement { DataContext: PreviewCardViewModel card })
        {
            CardActivated?.Invoke(card);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;

        if (sender is FrameworkElement { DataContext: PreviewCardViewModel card })
        {
            CardCloseRequested?.Invoke(card);
        }
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _source?.RemoveHook(WndProc);
        _source = null;
        CardActivated = null;
        CardCloseRequested = null;
    }
}
