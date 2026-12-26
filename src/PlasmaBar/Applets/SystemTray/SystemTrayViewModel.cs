using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using PlasmaBar.Panel;

namespace PlasmaBar.Applets.SystemTray;

/// <summary>
/// Projects ManagedShell's live notification area into the two collections the
/// panel shows: pinned (visible) icons and unpinned (hidden) icons. Also owns
/// balloon notification forwarding and tray-host placement updates.
/// </summary>
public sealed partial class SystemTrayViewModel : ObservableObject, IDisposable
{
    private readonly NotificationArea _notificationArea;
    private bool _disposed;

    [ObservableProperty]
    private bool _hasHiddenIcons;

    /// <summary>Hidden icons are on the panel too, so nothing is left for the popup.</summary>
    [ObservableProperty]
    private bool _showAll;

    partial void OnShowAllChanged(bool value) => UpdateHasHiddenIcons();

    public SystemTrayViewModel(NotificationArea notificationArea)
    {
        _notificationArea = notificationArea;
        HideReplacedIcons(_notificationArea.PinnedIcons);
        HideReplacedIcons(_notificationArea.UnpinnedIcons);

        if (_notificationArea.UnpinnedIcons is INotifyCollectionChanged unpinned)
        {
            unpinned.CollectionChanged += OnIconCollectionChanged;
        }

        if (_notificationArea.TrayIcons is INotifyCollectionChanged icons)
        {
            icons.CollectionChanged += OnIconCollectionChanged;
        }

        _notificationArea.NotificationBalloonShown += OnNotificationBalloonShown;

        UpdateHasHiddenIcons();
    }

    /// <summary>The system controls applet already shows network, volume and battery.</summary>
    private static void HideReplacedIcons(ICollectionView view)
    {
        Guid[] replaced =
        [
            new(NotificationArea.NETWORK_GUID),
            new(NotificationArea.VOLUME_GUID),
            new(NotificationArea.POWER_GUID)
        ];

        Predicate<object> original = view.Filter;
        view.Filter = item => original(item) && !(item is NotifyIcon icon && replaced.Contains(icon.GUID));
    }

    /// <summary>Icons shown directly on the panel.</summary>
    public ICollectionView VisibleIcons => _notificationArea.PinnedIcons;

    /// <summary>Icons shown in the hidden-icons popup.</summary>
    public ICollectionView HiddenIcons => _notificationArea.UnpinnedIcons;

    /// <summary>
    /// Raised for every balloon notification. The view model marks the event
    /// handled so ManagedShell does not also queue it as an unread balloon.
    /// </summary>
    public event EventHandler<NotificationBalloon>? BalloonShown;

    /// <summary>
    /// Tells tray-icon owners where the tray is on screen. Called with the rect
    /// of the panel that is actually hosting the icons.
    /// </summary>
    public void SetTrayHost(NativeMethods.Rect rect)
    {
        _notificationArea.SetTrayHostSizeData(new TrayHostSizeData
        {
            edge = PanelLayout.TrayEdge,
            rc = rect
        });
    }

    private void OnIconCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateHasHiddenIcons();
    }

    private void UpdateHasHiddenIcons()
    {
        bool hasHidden;

        try
        {
            hasHidden = !_notificationArea.UnpinnedIcons.IsEmpty;
        }
        catch
        {
            // A view can briefly be unavailable while its source is refreshed.
            hasHidden = _notificationArea.UnpinnedIcons.Cast<object>().Any();
        }

        HasHiddenIcons = hasHidden && !ShowAll;
    }

    private void OnNotificationBalloonShown(object? sender, NotificationBalloonEventArgs e)
    {
        if (_disposed || e.Balloon is null)
        {
            return;
        }

        e.Handled = true;
        BalloonShown?.Invoke(this, e.Balloon);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_notificationArea.UnpinnedIcons is INotifyCollectionChanged unpinned)
        {
            unpinned.CollectionChanged -= OnIconCollectionChanged;
        }

        if (_notificationArea.TrayIcons is INotifyCollectionChanged icons)
        {
            icons.CollectionChanged -= OnIconCollectionChanged;
        }

        _notificationArea.NotificationBalloonShown -= OnNotificationBalloonShown;
        BalloonShown = null;
    }
}
