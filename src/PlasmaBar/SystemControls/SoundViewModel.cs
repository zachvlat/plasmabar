using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;

namespace PlasmaBar.SystemControls;

/// <summary>One app in the volume list.</summary>
public sealed partial class AudioAppItem : ObservableObject
{
    private readonly string _key;
    private bool _syncing;
    private bool _applying;
    private long _lastChange = long.MinValue / 2;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private ImageSource? _icon;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph))]
    private int _volume;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph))]
    private bool _isMuted;

    public AudioAppItem(AudioApp app)
    {
        _key = app.Key;
        Update(app);
        if (app.Path.Length > 0)
        {
            _ = LoadIconAsync(app.Path);
        }
    }

    public string Key => _key;

    public string Glyph => Glyphs.Volume(Volume, IsMuted);

    public void Update(AudioApp app)
    {
        // A reading from before the user's last change would make the slider jump back.
        if (_applying || Environment.TickCount64 - _lastChange < 1000)
        {
            return;
        }

        _syncing = true;
        Name = app.Name;
        Volume = app.Volume;
        IsMuted = app.IsMuted;
        _syncing = false;
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    partial void OnVolumeChanged(int value) => _ = ApplyAsync();

    partial void OnIsMutedChanged(bool value) => _ = ApplyAsync();

    /// <summary>Applies the newest values only, so dragging a slider never queues up.</summary>
    private async Task ApplyAsync()
    {
        if (_syncing)
        {
            return;
        }

        _lastChange = Environment.TickCount64;
        if (_applying)
        {
            return;
        }

        _applying = true;
        try
        {
            int volume;
            bool muted;
            do
            {
                (volume, muted) = (Volume, IsMuted);
                await AudioMixer.SetAppAsync(_key, volume, muted);
            }
            while (volume != Volume || muted != IsMuted);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Audio: could not change the volume of an app.", ex);
        }
        finally
        {
            _applying = false;
        }
    }

    private async Task LoadIconAsync(string path)
    {
        try
        {
            Icon = await Task.Factory.StartNew(() =>
            {
                ImageSource icon = IconImageConverter.GetImageFromAssociatedIcon(path, IconSize.Large);
                icon?.Freeze();
                return icon;
            }, CancellationToken.None, TaskCreationOptions.None, IconHelper.IconScheduler);
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"Audio: no icon for an app ({ex.Message}).");
        }
    }
}

/// <summary>The Sound page: choice of devices and the volume of each app.</summary>
public sealed partial class SoundViewModel : ObservableObject
{
    // Windows has events for all this, but only while the page is open does it matter.
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private bool _reading;

    [ObservableProperty] private IReadOnlyList<AudioDevice> _outputs = [];
    [ObservableProperty] private IReadOnlyList<AudioDevice> _inputs = [];
    [ObservableProperty] private bool _hasInputs;
    [ObservableProperty] private string _message = string.Empty;

    public SoundViewModel() => _timer.Tick += (_, _) => _ = ReadAsync();

    public ObservableCollection<AudioAppItem> Apps { get; } = new();

    public void Start()
    {
        Message = string.Empty;
        _timer.Start();
        _ = ReadAsync();
    }

    public void Stop() => _timer.Stop();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SetDefault(AudioDevice device)
    {
        if (device.IsDefault)
        {
            return;
        }

        try
        {
            await AudioMixer.SetDefaultAsync(device);
            Message = string.Empty;
            FileLogger.Info($"Audio: default {(device.IsInput ? "input" : "output")} device changed.");
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Audio: could not change the default device.", ex);
            Message = "PlasmaBar could not switch the device. Choose it in Windows Settings instead.";
            ShellHelper.StartProcess("ms-settings:sound");
        }

        await ReadAsync();
    }

    private async Task ReadAsync()
    {
        if (_reading)
        {
            return;
        }

        _reading = true;
        try
        {
            AudioSnapshot found = await AudioMixer.ReadAsync();
            SetIfChanged(found.Devices.Where(d => !d.IsInput).ToList(), Outputs, list => Outputs = list);
            SetIfChanged(found.Devices.Where(d => d.IsInput).ToList(), Inputs, list => Inputs = list);
            HasInputs = Inputs.Count > 0;
            Show(found.Apps);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            FileLogger.Debug($"Audio: could not read the devices ({ex.Message}).");
            Message = "Windows' sound service does not respond.";
        }
        finally
        {
            _reading = false;
        }
    }

    /// <summary>Replacing an equal list would take the mouse highlight off its buttons.</summary>
    private static void SetIfChanged(
        List<AudioDevice> found, IReadOnlyList<AudioDevice> current, Action<IReadOnlyList<AudioDevice>> set)
    {
        if (!found.SequenceEqual(current))
        {
            set(found);
        }
    }

    private void Show(IReadOnlyList<AudioApp> found)
    {
        // Keep existing rows, or a slider would let go while it is dragged.
        foreach (AudioAppItem gone in Apps.Where(a => found.All(f => f.Key != a.Key)).ToList())
        {
            Apps.Remove(gone);
        }

        for (int i = 0; i < found.Count; i++)
        {
            int index = Apps.ToList().FindIndex(a => a.Key == found[i].Key);
            if (index < 0)
            {
                Apps.Insert(i, new AudioAppItem(found[i]));
                continue;
            }

            if (index != i)
            {
                Apps.Move(index, i);
            }

            Apps[i].Update(found[i]);
        }
    }
}
