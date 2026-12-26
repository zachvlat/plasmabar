using System.Runtime.InteropServices;
using System.Windows.Threading;
using static PlasmaBar.SystemControls.CoreAudio;

namespace PlasmaBar.SystemControls;

/// <summary>
/// Volume and mute of the default playback device, through Core Audio. Its COM
/// objects only work on the thread that created them, so use this on the UI thread.
/// </summary>
public sealed class AudioController : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly VolumeCallback _volumeCallback;
    private readonly DeviceCallback _deviceCallback;
    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _endpoint;

    public AudioController()
    {
        // Windows calls these on its own threads.
        _volumeCallback = new VolumeCallback(() => _dispatcher.BeginInvoke(() => Changed?.Invoke()));
        _deviceCallback = new DeviceCallback(() => _dispatcher.BeginInvoke(() =>
        {
            Connect();
            Changed?.Invoke();
        }));

        try
        {
            _enumerator = CreateEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(_deviceCallback);
            Connect();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            FileLogger.Warn("Audio: Core Audio is not available.", ex);
        }
    }

    /// <summary>Volume, mute or device changed, here or elsewhere. Raised on the UI thread.</summary>
    public event Action? Changed;

    public string DeviceName { get; private set; } = string.Empty;

    /// <summary>Volume from 0 to 100, or null without a playback device.</summary>
    public int? Volume
    {
        get => Read(e =>
        {
            e.GetMasterVolumeLevelScalar(out float level);
            return (int)Math.Round(level * 100);
        });
        set
        {
            if (value is { } volume)
            {
                Read(e =>
                {
                    e.SetMasterVolumeLevelScalar(Math.Clamp(volume, 0, 100) / 100f, IntPtr.Zero);
                    return 0;
                });
            }
        }
    }

    public bool Muted
    {
        get => Read(e =>
        {
            e.GetMute(out bool muted);
            return muted ? 1 : 0;
        }) == 1;
        set => Read(e =>
        {
            e.SetMute(value, IntPtr.Zero);
            return 0;
        });
    }

    private int? Read(Func<IAudioEndpointVolume, int> action)
    {
        if (_endpoint is null)
        {
            return null;
        }

        try
        {
            return action(_endpoint);
        }
        catch (COMException ex)
        {
            // The device was unplugged; its replacement is announced separately.
            FileLogger.Debug($"Audio: the device stopped responding (0x{ex.HResult:X8}).");
            return null;
        }
    }

    private void Connect()
    {
        try
        {
            _endpoint?.UnregisterControlChangeNotify(_volumeCallback);
        }
        catch (COMException)
        {
            // The old device is already gone.
        }

        _endpoint = null;
        DeviceName = string.Empty;

        if (_enumerator is null)
        {
            return;
        }

        try
        {
            Marshal.ThrowExceptionForHR(_enumerator.GetDefaultAudioEndpoint(Render, RoleMultimedia, out IMMDevice? device));
            _endpoint = Activate<IAudioEndpointVolume>(device!);
            _endpoint.RegisterControlChangeNotify(_volumeCallback);
            DeviceName = GetName(device!);
        }
        catch (COMException ex)
        {
            FileLogger.Info($"Audio: there is no usable playback device (0x{ex.HResult:X8}).");
        }
    }

    public void Dispose()
    {
        try
        {
            _endpoint?.UnregisterControlChangeNotify(_volumeCallback);
            _enumerator?.UnregisterEndpointNotificationCallback(_deviceCallback);
        }
        catch (COMException)
        {
            // Nothing left to release.
        }

        _endpoint = null;
        _enumerator = null;
    }

    private sealed class VolumeCallback(Action changed) : IAudioEndpointVolumeCallback
    {
        public void OnNotify(IntPtr data) => changed();
    }

    private sealed class DeviceCallback(Action defaultChanged) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string id, int state) { }

        public void OnDeviceAdded(string id) { }

        public void OnDeviceRemoved(string id) { }

        public void OnDefaultDeviceChanged(int flow, int role, string? id)
        {
            if (flow == Render && role == RoleMultimedia)
            {
                defaultChanged();
            }
        }

        public void OnPropertyValueChanged(string id, PropertyKey key) { }
    }
}
