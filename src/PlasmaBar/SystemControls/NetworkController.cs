using System.Diagnostics;
using Windows.Devices.Radios;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace PlasmaBar.SystemControls;

public enum ConnectionKind
{
    None,
    Wired,
    WiFi
}

public sealed record ConnectionStatus(ConnectionKind Kind, string Name, int Bars, bool HasInternet);

public sealed record WiFiNetwork(
    string Name, int Bars, bool IsSecured, bool IsEnterprise, bool IsSaved, bool IsConnected, WiFiAvailableNetwork Source)
{
    public string Glyph => Glyphs.WiFi(Bars);

    public string Status => IsConnected ? "Connected, click to disconnect" : IsSaved ? "Saved" : IsSecured ? "Secured" : "Open";
}

/// <summary>Connection status and Wi-Fi networks. The radio switches are in <see cref="Radios"/>.</summary>
public sealed class NetworkController : IDisposable
{
    private WiFiAdapter? _adapter;
    private Task? _scan;

    public NetworkController()
    {
        NetworkInformation.NetworkStatusChanged += OnStatusChanged;
    }

    /// <summary>Raised on any thread.</summary>
    public event Action? Changed;

    public static ConnectionStatus GetStatus()
    {
        try
        {
            ConnectionProfile? profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is not null)
            {
                bool wifi = profile.IsWlanConnectionProfile;
                return new ConnectionStatus(
                    wifi ? ConnectionKind.WiFi : ConnectionKind.Wired,
                    profile.ProfileName,
                    profile.GetSignalBars() ?? 4,
                    profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess);
            }
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"Network: could not read the status ({ex.Message}).");
        }

        return new ConnectionStatus(ConnectionKind.None, string.Empty, 0, false);
    }

    public bool IsScanning => _scan is { IsCompleted: false };

    /// <summary>Looks for networks again, which takes several seconds.</summary>
    public async Task ScanAsync()
    {
        WiFiAdapter adapter = await GetAdapterAsync();
        if (!IsScanning)
        {
            _scan = adapter.ScanAsync().AsTask();
        }

        await _scan!;
    }

    private async Task<WiFiAdapter> GetAdapterAsync()
    {
        if (_adapter is null)
        {
            if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed)
            {
                throw new InvalidOperationException("Windows does not allow apps to see Wi-Fi networks. Check the location privacy setting.");
            }

            _adapter = (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault()
                       ?? throw new InvalidOperationException("No Wi-Fi adapter was found.");
        }

        return _adapter;
    }

    /// <summary>The networks Windows knows about right now, strongest first.</summary>
    public async Task<IReadOnlyList<WiFiNetwork>> GetNetworksAsync()
    {
        WiFiAdapter adapter = await GetAdapterAsync();
        ConnectionProfile? connected = await adapter.NetworkAdapter.GetConnectedProfileAsync();
        string connectedName = connected is { IsWlanConnectionProfile: true }
            ? connected.WlanConnectionProfileDetails.GetConnectedSsid()
            : string.Empty;
        var saved = NetworkInformation.GetConnectionProfiles()
            .Where(p => p.IsWlanConnectionProfile)
            .Select(p => p.ProfileName)
            .ToHashSet();

        // One network often has several access points; keep the strongest.
        return adapter.NetworkReport.AvailableNetworks
            .Where(n => n.Ssid.Length > 0)
            .GroupBy(n => n.Ssid)
            .Select(g => g.MaxBy(n => n.NetworkRssiInDecibelMilliwatts)!)
            .Select(n => new WiFiNetwork(
                n.Ssid,
                n.SignalBars,
                n.SecuritySettings.NetworkAuthenticationType != NetworkAuthenticationType.Open80211,
#pragma warning disable CA1416 // Older Windows versions never report the newer values.
                n.SecuritySettings.NetworkAuthenticationType is NetworkAuthenticationType.Rsna
                    or NetworkAuthenticationType.Wpa
                    or NetworkAuthenticationType.Wpa3Enterprise
                    or NetworkAuthenticationType.Wpa3Enterprise192Bits,
#pragma warning restore CA1416
                saved.Contains(n.Ssid),
                n.Ssid == connectedName,
                n))
            .OrderByDescending(n => n.IsConnected)
            .ThenByDescending(n => n.Bars)
            .ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Joins a network and returns null, or an explanation when it fails.</summary>
    public async Task<string?> ConnectAsync(WiFiNetwork network, string? password)
    {
        if (network.IsSaved && password is null)
        {
            return await ConnectSavedAsync(network.Name);
        }

        var credential = new PasswordCredential();
        if (!string.IsNullOrEmpty(password))
        {
            credential.Password = password;
        }

        WiFiConnectionResult result = await _adapter!.ConnectAsync(
            network.Source, WiFiReconnectionKind.Automatic, credential);

        return result.ConnectionStatus switch
        {
            WiFiConnectionStatus.Success => null,
            WiFiConnectionStatus.InvalidCredential => "The password is not correct.",
            WiFiConnectionStatus.Timeout => "The network did not respond.",
            WiFiConnectionStatus.NetworkNotAvailable => "The network is out of range.",
            _ => "Could not connect."
        };
    }

    public void Disconnect() => _adapter?.Disconnect();

    /// <summary>Uses the password Windows already stores for a known network.</summary>
    private async Task<string?> ConnectSavedAsync(string name)
    {
        var start = new ProcessStartInfo("netsh.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in new[] { "wlan", "connect", $"name={name}" })
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        await process.WaitForExitAsync();

        // netsh only starts the attempt; wait to see how it ends.
        for (int i = 0; process.ExitCode == 0 && i < 20; i++)
        {
            await Task.Delay(500);
            ConnectionProfile? profile = await _adapter!.NetworkAdapter.GetConnectedProfileAsync();
            if (profile is { IsWlanConnectionProfile: true } &&
                profile.WlanConnectionProfileDetails.GetConnectedSsid() == name)
            {
                return null;
            }
        }

        return "Could not connect.";
    }

    private void OnStatusChanged(object sender) => Changed?.Invoke();

    public void Dispose() => NetworkInformation.NetworkStatusChanged -= OnStatusChanged;
}

/// <summary>The Wi-Fi and Bluetooth on/off switches.</summary>
public static class Radios
{
    public static async Task<Radio?> FindAsync(RadioKind kind)
    {
        try
        {
            return (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == kind);
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"Radios: could not read {kind}.", ex);
            return null;
        }
    }

    public static async Task SetAsync(Radio radio, bool on)
    {
        if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed)
        {
            RadioAccessStatus result = await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
            FileLogger.Info($"Radios: {radio.Kind} on={on}, result {result}.");
        }
    }
}
