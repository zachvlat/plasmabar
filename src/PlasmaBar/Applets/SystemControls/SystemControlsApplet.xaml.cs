using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using PlasmaBar.Panel;
using PlasmaBar.SystemControls;

namespace PlasmaBar.Applets.SystemControls;

public partial class SystemControlsApplet : UserControl
{
    private readonly Action _close;
    private readonly DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private PanelViewModel? _panel;

    public SystemControlsApplet()
    {
        _close = () => ControlsPopup.IsOpen = false;
        InitializeComponent();

        _bannerTimer.Tick += (_, _) => CloseBanner();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // The popup belongs to one panel, so shortcuts and banners use the primary one.
        _panel = DataContext as PanelViewModel;
        if (_panel is null)
        {
            return;
        }

        ((FrameworkElement)Content).DataContext = _panel.Controls;
        if (_panel.IsPrimary)
        {
            _panel.Controls.ToggleRequested += Toggle;
            _panel.Controls.Notifications.Arrived += OnNotificationArrived;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_panel is { IsPrimary: true })
        {
            _panel.Controls.ToggleRequested -= Toggle;
            _panel.Controls.Notifications.Arrived -= OnNotificationArrived;
        }

        ControlsPopup.IsOpen = false;
        _panel?.Controls.Closed();
        _panel = null;
        CloseBanner();
    }

    private void OnClick(object sender, RoutedEventArgs e) => Toggle();

    private void Toggle()
    {
        if (!ControlsPopup.IsOpen)
        {
            CloseBanner();
            _panel?.Controls.Opening();
        }

        ControlsPopup.IsOpen = !ControlsPopup.IsOpen;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        _panel?.Controls.ChangeVolume(Math.Sign(e.Delta) * 2);
    }

    private void OnPopupOpened(object sender, EventArgs e) => PopupCoordinator.Instance.Opened(
        _close,
        () => PopupCoordinator.GetPopupBounds(ControlsPopup),
        () => PopupCoordinator.GetElementBounds(ControlsButton));

    private void OnPopupClosed(object sender, EventArgs e)
    {
        // A quick reopen can deliver this event late.
        if (!ControlsPopup.IsOpen)
        {
            _panel?.Controls.Closed();
            PopupCoordinator.Instance.Closed(_close);
        }
    }

    #region Notifications

    private static AppNotification? GetNotification(object sender) =>
        (sender as FrameworkElement)?.DataContext as AppNotification;

    private void OnNotificationClick(object sender, RoutedEventArgs e)
    {
        if (GetNotification(sender) is { } item)
        {
            ControlsPopup.IsOpen = false;
            _panel?.Controls.Notifications.Open(item);
        }
    }

    private void OnNotificationDismiss(object sender, RoutedEventArgs e)
    {
        if (GetNotification(sender) is { } item)
        {
            _panel?.Controls.Notifications.Dismiss(item);
        }
    }

    private void OnNotificationArrived(AppNotification item)
    {
        // The open popup already lists it.
        if (_panel is null || !_panel.Controls.ShowsBanners || ControlsPopup.IsOpen)
        {
            return;
        }

        // Not registered with PopupCoordinator: a banner must not close the
        // popup the user is working in.
        ((FrameworkElement)BannerPopup.Child).DataContext = item;
        BannerPopup.IsOpen = true;
        _bannerTimer.Stop();
        _bannerTimer.Start();
        FileLogger.Debug("Notifications: banner shown.");
    }

    private void OnBannerClick(object sender, MouseButtonEventArgs e)
    {
        CloseBanner();
        if (GetNotification(sender) is { } item)
        {
            _panel?.Controls.Notifications.Open(item);
        }
    }

    private void OnBannerClose(object sender, RoutedEventArgs e) => CloseBanner();

    private void CloseBanner()
    {
        _bannerTimer.Stop();
        BannerPopup.IsOpen = false;
    }

    #endregion

    /// <summary>Right-aligned with the button. Must be public for the XAML converter.</summary>
    public CustomPopupPlacement[] OnPopupPlacement(Size popupSize, Size targetSize, Point offset) =>
        PanelLayout.PlacePopup(popupSize, targetSize);
}
