using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using PlasmaBar.Panel;

namespace PlasmaBar.Applets.SystemTray;

public partial class SystemTrayApplet : UserControl
{
    private readonly Action _closeHiddenPopup;
    private readonly Action _closeBalloon;

    private PanelViewModel? _panel;
    private NotificationBalloon? _balloon;
    private DispatcherTimer? _balloonTimer;

    public SystemTrayApplet()
    {
        _closeHiddenPopup = CloseHiddenPopup;
        _closeBalloon = CloseBalloon;
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _panel = DataContext as PanelViewModel;

        if (_panel is { IsPrimary: true })
        {
            _panel.Tray.BalloonShown += OnBalloonShown;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_panel is { IsPrimary: true })
        {
            _panel.Tray.BalloonShown -= OnBalloonShown;
        }

        _panel = null;
        CloseHiddenPopup();
        CloseBalloon();
    }

    #region Icon mouse forwarding

    private static NotifyIcon? GetIcon(object sender) =>
        (sender as FrameworkElement)?.DataContext as NotifyIcon;

    private void OnTrayIconMouseEnter(object sender, MouseEventArgs e)
    {
        if (GetIcon(sender) is not { } icon || sender is not FrameworkElement element)
        {
            return;
        }

        UpdateIconPlacement(icon, element);
        icon.IconMouseEnter(MouseHelper.GetCursorPositionParam());
        e.Handled = true;
    }

    private void OnTrayIconMouseLeave(object sender, MouseEventArgs e)
    {
        if (GetIcon(sender) is { } icon)
        {
            icon.IconMouseLeave(MouseHelper.GetCursorPositionParam());
            e.Handled = true;
        }
    }

    private void OnTrayIconMouseMove(object sender, MouseEventArgs e)
    {
        if (GetIcon(sender) is { } icon)
        {
            icon.IconMouseMove(MouseHelper.GetCursorPositionParam());
            e.Handled = true;
        }
    }

    private void OnTrayIconMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        UpdateTrayHost();

        // Left clicks are forwarded on mouse up so ManagedShell can detect
        // double clicks, exactly like Explorer's own notification area.
        if (e.ChangedButton == MouseButton.Left)
        {
            return;
        }

        GetIcon(sender)?.IconMouseDown(
            e.ChangedButton,
            MouseHelper.GetCursorPositionParam(),
            System.Windows.Forms.SystemInformation.DoubleClickTime);
    }

    private void OnTrayIconMouseUp(object sender, MouseButtonEventArgs e)
    {
        NotifyIcon? icon = GetIcon(sender);
        if (icon is null)
        {
            return;
        }

        e.Handled = true;

        uint mouse = MouseHelper.GetCursorPositionParam();
        int doubleClickTime = System.Windows.Forms.SystemInformation.DoubleClickTime;

        if (e.ChangedButton == MouseButton.Left)
        {
            icon.IconMouseDown(e.ChangedButton, mouse, doubleClickTime);
        }

        icon.IconMouseUp(e.ChangedButton, mouse, doubleClickTime);

        if (HiddenIconsPopup.IsOpen)
        {
            // Let the owner's context menu finish opening before the popup
            // disappears from underneath it.
            Dispatcher.BeginInvoke(new Action(() => HiddenIconsPopup.IsOpen = false), DispatcherPriority.Input);
        }
    }

    private static void UpdateIconPlacement(NotifyIcon icon, FrameworkElement element)
    {
        Point location = element.PointToScreen(new Point(0, 0));
        DpiScale dpi = VisualTreeHelper.GetDpi(element);

        icon.Placement = new NativeMethods.Rect
        {
            Left = (int)location.X,
            Top = (int)location.Y,
            Right = (int)(location.X + (element.ActualWidth * dpi.DpiScaleX)),
            Bottom = (int)(location.Y + (element.ActualHeight * dpi.DpiScaleY))
        };
    }

    private void UpdateTrayHost()
    {
        if (_panel is null)
        {
            return;
        }

        Point location = PointToScreen(new Point(0, 0));
        DpiScale dpi = VisualTreeHelper.GetDpi(this);

        _panel.Tray.SetTrayHost(new NativeMethods.Rect
        {
            Left = (int)location.X,
            Top = (int)location.Y,
            Right = (int)(location.X + (ActualWidth * dpi.DpiScaleX)),
            Bottom = (int)(location.Y + (ActualHeight * dpi.DpiScaleY))
        });
    }

    #endregion

    #region Hidden icons popup

    private void OnHiddenIconsClick(object sender, RoutedEventArgs e)
    {
        if (HiddenIconsPopup.IsOpen)
        {
            HiddenIconsPopup.IsOpen = false;
            return;
        }

        HiddenIconsPopup.IsOpen = true;
    }

    private void OnHiddenIconsPopupOpened(object sender, EventArgs e)
    {
        PopupCoordinator.Instance.Opened(
            _closeHiddenPopup,
            () => PopupCoordinator.GetPopupBounds(HiddenIconsPopup),
            () => PopupCoordinator.GetElementBounds(HiddenIconsButton));
    }

    private void OnHiddenIconsPopupClosed(object sender, EventArgs e)
    {
        // A quick close/open can deliver the old Closed event after the popup
        // has already reopened; do not unregister the new popup in that case.
        if (HiddenIconsPopup.IsOpen)
        {
            return;
        }

        PopupCoordinator.Instance.Closed(_closeHiddenPopup);
    }

    private void CloseHiddenPopup()
    {
        if (HiddenIconsPopup.IsOpen)
        {
            HiddenIconsPopup.IsOpen = false;
        }
    }

    #endregion

    #region Balloon notifications

    private void OnBalloonShown(object? sender, NotificationBalloon balloon)
    {
        Dispatcher.BeginInvoke(new Action(() => ShowBalloon(balloon)));
    }

    private void ShowBalloon(NotificationBalloon balloon)
    {
        if (!IsLoaded)
        {
            return;
        }

        CloseBalloon();

        _balloon = balloon;
        BalloonPopup.DataContext = balloon;
        BalloonPopup.PlacementTarget = this;
        FileLogger.Debug($"Balloon: opening toast '{balloon.Title}' timeout={balloon.Timeout}.");
        BalloonPopup.IsOpen = true;

        if ((balloon.Flags & NativeMethods.NIIF.NOSOUND) == 0)
        {
            SoundHelper.PlayNotificationSound();
        }

        balloon.SetVisibility(BalloonVisibility.Visible);

        int timeout = Math.Clamp(balloon.Timeout, 3000, 60000);
        _balloonTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(timeout)
        };
        _balloonTimer.Tick += OnBalloonTimerTick;
        _balloonTimer.Start();
    }

    private void OnBalloonPopupOpened(object sender, EventArgs e)
    {
        FileLogger.Debug("Balloon: popup opened.");
        PopupCoordinator.Instance.Opened(
            _closeBalloon,
            () => PopupCoordinator.GetPopupBounds(BalloonPopup));
    }

    private void OnBalloonPopupClosed(object sender, EventArgs e)
    {
        FileLogger.Debug($"Balloon: popup closed (IsOpen={BalloonPopup.IsOpen}, balloon={_balloon?.Title ?? "<null>"}).");

        // A new balloon may have reopened the popup before this close event
        // arrived; that new balloon owns the timer and the coordinator now.
        if (BalloonPopup.IsOpen)
        {
            return;
        }

        PopupCoordinator.Instance.Closed(_closeBalloon);

        _balloonTimer?.Stop();
        _balloonTimer = null;

        if (_balloon is { } balloon)
        {
            _balloon = null;
            balloon.SetVisibility(BalloonVisibility.Hidden);
        }
    }

    private void OnBalloonTimerTick(object? sender, EventArgs e)
    {
        FileLogger.Debug($"Balloon: timeout tick for '{_balloon?.Title ?? "<null>"}'.");
        _balloonTimer?.Stop();
        _balloonTimer = null;

        NotificationBalloon? balloon = _balloon;
        _balloon = null;

        if (BalloonPopup.IsOpen)
        {
            BalloonPopup.IsOpen = false;
        }

        balloon?.SetVisibility(BalloonVisibility.TimedOut);
    }

    private void OnBalloonClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        _balloonTimer?.Stop();
        _balloonTimer = null;

        NotificationBalloon? balloon = _balloon;
        _balloon = null;

        if (BalloonPopup.IsOpen)
        {
            BalloonPopup.IsOpen = false;
        }

        if (balloon is not null)
        {
            balloon.Click();
            balloon.SetVisibility(BalloonVisibility.Hidden);
        }
    }

    private void OnBalloonRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void CloseBalloon()
    {
        FileLogger.Debug($"Balloon: CloseBalloon called (balloon={_balloon?.Title ?? "<null>"}, IsOpen={BalloonPopup.IsOpen}).");
        _balloonTimer?.Stop();
        _balloonTimer = null;

        NotificationBalloon? balloon = _balloon;
        _balloon = null;

        if (BalloonPopup.IsOpen)
        {
            BalloonPopup.IsOpen = false;
        }

        balloon?.SetVisibility(BalloonVisibility.Hidden);
    }

    #endregion

    /// <summary>
    /// Align popups to the right edge of their anchor and open above it.
    /// Must be public: the XAML type converter binds delegate-valued properties
    /// through <c>Delegate.CreateDelegate</c>, which only sees public methods.
    /// </summary>
    public CustomPopupPlacement[] OnPopupPlacement(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        return new[]
        {
            new CustomPopupPlacement(
                new Point(targetSize.Width - popupSize.Width, -popupSize.Height - 6),
                PopupPrimaryAxis.Horizontal)
        };
    }
}
