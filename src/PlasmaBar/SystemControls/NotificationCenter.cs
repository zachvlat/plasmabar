using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ManagedShell.Common.Helpers;
using Windows.ApplicationModel;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PlasmaBar.SystemControls;

public sealed record AppNotification(
    uint Id, string AppName, string AppId, ImageSource? Icon, string Title, string Body, DateTime Time)
{
    public string TimeText => Time.ToString("t");
}

/// <summary>
/// Mirrors Windows' notification list. Apps without a package identity get no
/// change events, so the list is read every few seconds.
/// </summary>
public sealed partial class NotificationCenter : ObservableObject, IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly HashSet<uint> _seen = new();
    private UserNotificationListener? _listener;
    private bool _firstRead = true;
    private bool _reading;

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private string _emptyText = "No notifications";

    public NotificationCenter()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += async (_, _) => await ReadAsync();
        _ = StartAsync();
    }

    /// <summary>Newest first.</summary>
    public ObservableCollection<AppNotification> Items { get; } = new();

    /// <summary>A notification that arrived while PlasmaBar was running.</summary>
    public event Action<AppNotification>? Arrived;

    public void Open(AppNotification item)
    {
        Dismiss(item);
        if (item.AppId.Length > 0)
        {
            ShellHelper.StartProcess("appx:" + item.AppId);
        }
    }

    public void Dismiss(AppNotification item)
    {
        Items.Remove(item);
        Count = Items.Count;

        try
        {
            _listener?.RemoveNotification(item.Id);
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"Notifications: already gone ({ex.Message.Trim()}).");
        }
    }

    [RelayCommand]
    private void DismissAll()
    {
        foreach (AppNotification item in Items.ToList())
        {
            Dismiss(item);
        }
    }

    private async Task StartAsync()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            if (await _listener.RequestAccessAsync() != UserNotificationListenerAccessStatus.Allowed)
            {
                EmptyText = "Notification access is turned off in Windows Settings";
                FileLogger.Warn("Notifications: Windows does not allow access.");
                return;
            }

            await ReadAsync();
            _timer.Start();
        }
        catch (Exception ex)
        {
            EmptyText = "Notifications are not available";
            FileLogger.Warn("Notifications: not available.", ex);
        }
    }

    private async Task ReadAsync()
    {
        if (_reading || _listener is null)
        {
            return;
        }

        _reading = true;
        try
        {
            IReadOnlyList<UserNotification> current =
                await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var ids = current.Select(n => n.Id).ToHashSet();

            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (!ids.Contains(Items[i].Id))
                {
                    Items.RemoveAt(i);
                }
            }

            foreach (UserNotification source in current.OrderBy(n => n.CreationTime))
            {
                if (!_seen.Add(source.Id))
                {
                    continue;
                }

                AppNotification item = await ConvertAsync(source);
                Items.Insert(0, item);
                if (!_firstRead)
                {
                    Arrived?.Invoke(item);
                }
            }

            _seen.IntersectWith(ids);
            _firstRead = false;
            Count = Items.Count;
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"Notifications: could not read the list ({ex.Message.Trim()}).");
        }
        finally
        {
            _reading = false;
        }
    }

    private static async Task<AppNotification> ConvertAsync(UserNotification source)
    {
        string name = "Notification";
        string id = string.Empty;
        ImageSource? icon = null;

        try
        {
            // Windows does not know the sender of every notification and throws.
            AppInfo app = source.AppInfo;
            name = app.DisplayInfo.DisplayName;
            id = app.AppUserModelId;
            icon = await LoadIconAsync(app);
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"Notifications: incomplete sender details ({ex.GetType().Name}).");
        }

        string[] texts = [];
        try
        {
            texts = source.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?
                .GetTextElements().Select(t => t.Text).ToArray() ?? [];
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"Notifications: no readable text ({ex.GetType().Name}).");
        }

        return new AppNotification(
            source.Id, name, id, icon,
            texts.FirstOrDefault() ?? name,
            string.Join(Environment.NewLine, texts.Skip(1)),
            source.CreationTime.LocalDateTime);
    }

    private static async Task<ImageSource?> LoadIconAsync(AppInfo app)
    {
        var logo = app.DisplayInfo.GetLogo(new Windows.Foundation.Size(32, 32));
        if (logo is null)
        {
            return null;
        }

        using var stream = await logo.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(memory);
        memory.Position = 0;

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = memory;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public void Dispose() => _timer.Stop();
}
