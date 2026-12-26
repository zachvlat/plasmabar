using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ManagedShell.Common.Helpers;
using Microsoft.Win32;
using PlasmaBar.Settings;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using PowerStatus = System.Windows.Forms.PowerStatus;

namespace PlasmaBar.SystemControls;

public enum ControlsPage
{
    Main,
    WiFi,
    Bluetooth,
    Sound
}

public sealed record BluetoothItem(string Name, bool IsConnected)
{
    public string Status => IsConnected ? "Connected" : "Not connected";
}

/// <summary>State behind the system controls button and popup, shared by every panel.</summary>
public sealed partial class SystemControlsViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly bool _explorerIsShell = ShellMode.IsExplorerTheShell();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly AudioController _audio = new();
    private readonly BrightnessController _brightnessControl = new();
    private readonly NetworkController _network = new();
    private readonly DispatcherTimer _slowTimer;
    private Radio? _wifiRadio;
    private Radio? _bluetoothRadio;

    // True while values are being read, so they are not written straight back.
    private bool _syncing;

    [ObservableProperty] private bool _hasAudio;
    [ObservableProperty] private int _volume;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private string _audioDevice = string.Empty;
    [ObservableProperty] private string _volumeGlyph = Glyphs.VolumeMute;

    /// <summary>
    /// Drawn faintly behind the speaker. The font puts quieter speakers in the
    /// left part of their box, which looks off-centre without the missing waves.
    /// </summary>
    [ObservableProperty] private string _volumeWaves = string.Empty;

    [ObservableProperty] private bool _hasBrightness;
    [ObservableProperty] private int _brightness;

    [ObservableProperty] private string _networkGlyph = Glyphs.Offline;
    [ObservableProperty] private string _networkText = "Not connected";
    [ObservableProperty] private bool _hasWiFi;
    [ObservableProperty] private bool _isWiFiOn;
    [ObservableProperty] private string _wiFiText = "Off";

    [ObservableProperty] private bool _hasBluetooth;
    [ObservableProperty] private bool _isBluetoothOn;
    [ObservableProperty] private string _bluetoothText = "Off";

    [ObservableProperty] private bool _hasBattery;
    [ObservableProperty] private string _batteryGlyph = Glyphs.Battery(100, false);
    [ObservableProperty] private string _batteryText = string.Empty;

    [ObservableProperty] private bool _doNotDisturb;
    [ObservableProperty] private ControlsPage _page;
    [ObservableProperty] private string _pageMessage = string.Empty;

    public SystemControlsViewModel(AppSettings settings)
    {
        _settings = settings;
        _doNotDisturb = settings.DoNotDisturb;

        _audio.Changed += ReadAudio;
        _network.Changed += () => _dispatcher.BeginInvoke(() =>
        {
            ReadNetwork();
            if (Page == ControlsPage.WiFi)
            {
                _ = ListNetworksAsync();
            }
        });
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        // Signal strength and battery level drift without any event.
        _slowTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _slowTimer.Tick += (_, _) =>
        {
            ReadNetwork();
            ReadBattery();
        };
        _slowTimer.Start();

        ReadAudio();
        ReadNetwork();
        ReadBattery();
        _ = LoadRadiosAsync();
        _ = ReadBrightnessAsync();
    }

    public NotificationCenter Notifications { get; } = new();

    public SoundViewModel Sound { get; } = new();

    public ObservableCollection<WiFiNetwork> Networks { get; } = new();

    public ObservableCollection<BluetoothItem> BluetoothDevices { get; } = new();

    /// <summary>
    /// Asks the user for the password of the named network and passes it to the
    /// function, which returns null once connected or else an explanation.
    /// </summary>
    public Action<string, Func<string, Task<string?>>>? AskPassword { get; set; }

    /// <summary>A keyboard shortcut asked to open or close the popup.</summary>
    public event Action? ToggleRequested;

    public void RequestToggle() => ToggleRequested?.Invoke();

    /// <summary>Without Explorer, Windows collects notifications but shows no banners.</summary>
    public bool ShowsBanners => !DoNotDisturb && !_explorerIsShell && !IsFullScreen();

    /// <summary>True while a full-screen app, such as a game, must not be covered.</summary>
    public Func<bool> IsFullScreen { get; init; } = () => false;

    /// <summary>Called each time the popup opens.</summary>
    public void Opening()
    {
        Page = ControlsPage.Main;
        ReadAudio();
        ReadNetwork();
        ReadBattery();
        _ = ReadBrightnessAsync();
    }

    /// <summary>Called each time the popup closes.</summary>
    public void Closed() => Sound.Stop();

    partial void OnPageChanged(ControlsPage value)
    {
        if (value == ControlsPage.Sound)
        {
            Sound.Start();
        }
        else
        {
            Sound.Stop();
        }
    }

    #region Volume and brightness

    public void ChangeVolume(int delta)
    {
        if (HasAudio)
        {
            _audio.Volume = Volume + delta;
            if (delta > 0)
            {
                _audio.Muted = false;
            }
        }
    }

    [RelayCommand]
    public void ToggleMute() => _audio.Muted = !_audio.Muted;

    [RelayCommand]
    private void ShowSound() => Page = ControlsPage.Sound;

    partial void OnVolumeChanged(int value)
    {
        if (!_syncing)
        {
            _audio.Volume = value;
        }
    }

    private void ReadAudio()
    {
        int? volume = _audio.Volume;
        bool muted = _audio.Muted;

        _syncing = true;
        HasAudio = volume is not null;
        Volume = volume ?? 0;
        IsMuted = muted;
        AudioDevice = _audio.DeviceName;
        VolumeGlyph = Glyphs.Volume(volume ?? 0, muted || volume is null);
        VolumeWaves = muted || volume is null ? string.Empty : Glyphs.VolumeFull;
        _syncing = false;
    }

    partial void OnBrightnessChanged(int value)
    {
        if (!_syncing)
        {
            _brightnessControl.Set(value);
        }
    }

    private async Task ReadBrightnessAsync()
    {
        int? value = await BrightnessController.GetAsync();
        _syncing = true;
        HasBrightness = value is not null;
        Brightness = value ?? 0;
        _syncing = false;
    }

    #endregion

    #region Network

    private async void ReadNetwork()
    {
        ConnectionStatus status = await Task.Run(NetworkController.GetStatus);

        NetworkGlyph = status.Kind switch
        {
            ConnectionKind.WiFi => Glyphs.WiFi(status.Bars),
            ConnectionKind.Wired => Glyphs.Ethernet,
            _ => Glyphs.Offline
        };
        NetworkText = status.Kind == ConnectionKind.None
            ? "Not connected"
            : status.HasInternet ? status.Name : $"{status.Name} (no internet)";
        WiFiText = !IsWiFiOn ? "Off" : status.Kind == ConnectionKind.WiFi ? status.Name : "Not connected";
    }

    [RelayCommand]
    private Task ToggleWiFi() => ToggleRadioAsync(_wifiRadio, IsWiFiOn);

    // The page can be left and opened again while a scan is still running.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ShowWiFi()
    {
        Page = ControlsPage.WiFi;
        if (!IsWiFiOn)
        {
            Networks.Clear();
            PageMessage = "Wi-Fi is off";
            return;
        }

        const string Searching = "Searching…";
        string result = string.Empty;
        PageMessage = Searching;
        try
        {
            // Show what Windows already knows; the scan takes several seconds.
            await ListNetworksAsync();
            await _network.ScanAsync();
            await ListNetworksAsync();
            result = Networks.Count == 0 ? "No networks found" : string.Empty;
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Network: the Wi-Fi scan failed.", ex);
            result = ex is InvalidOperationException ? ex.Message : "Could not search for networks";
        }

        // Meanwhile the message may belong to another page or to a connection attempt.
        if (Page == ControlsPage.WiFi && PageMessage == Searching)
        {
            PageMessage = result;
        }
    }

    private async Task ListNetworksAsync()
    {
        IReadOnlyList<WiFiNetwork> found = await _network.GetNetworksAsync();
        if (found.Count == 0 && _network.IsScanning)
        {
            // The list can be incomplete during a scan, so never blank the page.
            return;
        }

        Networks.Clear();
        foreach (WiFiNetwork network in found)
        {
            Networks.Add(network);
        }
    }

    [RelayCommand]
    private async Task Connect(WiFiNetwork network)
    {
        if (network.IsConnected)
        {
            // The list follows when Windows reports the change.
            _network.Disconnect();
            return;
        }

        if (network.IsSaved || !network.IsSecured)
        {
            PageMessage = $"Connecting to {network.Name}…";
            string? error = await TryConnectAsync(network, null);
            PageMessage = error ?? string.Empty;
            if (error is null)
            {
                return;
            }
        }

        if (network.IsEnterprise)
        {
            // These need a user name, certificates and so on.
            OpenSettings("network-wifi");
        }
        else if (network.IsSecured)
        {
            // Also reached when the saved password no longer works.
            AskPassword?.Invoke(network.Name, password => TryConnectAsync(network, password));
        }
    }

    private async Task<string?> TryConnectAsync(WiFiNetwork network, string? password)
    {
        string? error;
        try
        {
            error = await _network.ConnectAsync(network, password);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Network: could not connect.", ex);
            error = "Could not connect.";
        }

        FileLogger.Info($"Network: connecting {(error is null ? "succeeded" : "failed: " + error)}.");
        ReadNetwork();
        return error;
    }

    #endregion

    #region Bluetooth and radios

    private async Task LoadRadiosAsync()
    {
        _wifiRadio = await Radios.FindAsync(RadioKind.WiFi);
        _bluetoothRadio = await Radios.FindAsync(RadioKind.Bluetooth);

        foreach (Radio? radio in new[] { _wifiRadio, _bluetoothRadio })
        {
            if (radio is not null)
            {
                radio.StateChanged += OnRadioChanged;
            }
        }

        ReadRadios();
    }

    private void OnRadioChanged(Radio sender, object args) => _dispatcher.BeginInvoke(ReadRadios);

    private void ReadRadios()
    {
        HasWiFi = _wifiRadio is not null;
        IsWiFiOn = _wifiRadio?.State == RadioState.On;
        HasBluetooth = _bluetoothRadio is not null;
        IsBluetoothOn = _bluetoothRadio?.State == RadioState.On;
        BluetoothText = IsBluetoothOn ? "On" : "Off";

        // The buttons flip themselves when clicked, even if Windows then refuses.
        OnPropertyChanged(nameof(IsWiFiOn));
        OnPropertyChanged(nameof(IsBluetoothOn));
        ReadNetwork();
    }

    private async Task ToggleRadioAsync(Radio? radio, bool isOn)
    {
        if (radio is not null)
        {
            try
            {
                await Radios.SetAsync(radio, !isOn);
            }
            catch (Exception ex)
            {
                FileLogger.Warn($"Radios: could not switch {radio.Kind}.", ex);
            }
        }

        ReadRadios();
    }

    [RelayCommand]
    private Task ToggleBluetooth() => ToggleRadioAsync(_bluetoothRadio, IsBluetoothOn);

    [RelayCommand]
    private async Task ShowBluetooth()
    {
        Page = ControlsPage.Bluetooth;
        BluetoothDevices.Clear();
        PageMessage = "Loading…";

        try
        {
            var items = new List<BluetoothItem>();
            foreach (DeviceInformation info in await DeviceInformation.FindAllAsync(
                         BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
            {
                using BluetoothDevice? device = await BluetoothDevice.FromIdAsync(info.Id);
                items.Add(new BluetoothItem(info.Name, device?.ConnectionStatus == BluetoothConnectionStatus.Connected));
            }

            foreach (DeviceInformation info in await DeviceInformation.FindAllAsync(
                         BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)))
            {
                using BluetoothLEDevice? device = await BluetoothLEDevice.FromIdAsync(info.Id);
                items.Add(new BluetoothItem(info.Name, device?.ConnectionStatus == BluetoothConnectionStatus.Connected));
            }

            BluetoothDevices.Clear();
            foreach (BluetoothItem item in items.OrderByDescending(i => i.IsConnected).ThenBy(i => i.Name))
            {
                BluetoothDevices.Add(item);
            }

            PageMessage = items.Count == 0 ? "No paired devices" : string.Empty;
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Bluetooth: could not list the devices.", ex);
            PageMessage = "Could not list Bluetooth devices";
        }
    }

    #endregion

    #region Battery, notifications and settings

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => _dispatcher.BeginInvoke(ReadBattery);

    private void ReadBattery()
    {
        PowerStatus status = System.Windows.Forms.SystemInformation.PowerStatus;
        HasBattery = (status.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 &&
                     status.BatteryLifePercent <= 1;
        if (!HasBattery)
        {
            return;
        }

        int percent = (int)Math.Round(status.BatteryLifePercent * 100);
        bool pluggedIn = status.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        BatteryGlyph = Glyphs.Battery(percent, pluggedIn);

        string detail = pluggedIn
            ? percent >= 100 ? ", fully charged" : ", plugged in"
            : status.BatteryLifeRemaining > 0
                ? $", {TimeSpan.FromSeconds(status.BatteryLifeRemaining):h\\:mm} left"
                : string.Empty;
        BatteryText = $"{percent}%{detail}";
    }

    [RelayCommand]
    private void ToggleDoNotDisturb() => DoNotDisturb = !DoNotDisturb;

    partial void OnDoNotDisturbChanged(bool value)
    {
        _settings.DoNotDisturb = value;
        SettingsService.Save(_settings);
    }

    [RelayCommand]
    private void Back() => Page = ControlsPage.Main;

    [RelayCommand]
    private static void OpenSettings(string page) => ShellHelper.StartProcess("ms-settings:" + page);

    #endregion

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        foreach (Radio? radio in new[] { _wifiRadio, _bluetoothRadio })
        {
            if (radio is not null)
            {
                radio.StateChanged -= OnRadioChanged;
            }
        }

        _slowTimer.Stop();
        Sound.Stop();
        Notifications.Dispose();
        _network.Dispose();
        _audio.Dispose();
    }
}
