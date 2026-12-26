using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using static PlasmaBar.SystemControls.CoreAudio;

namespace PlasmaBar.SystemControls;

public sealed record AudioDevice(string Id, string Name, bool IsInput, bool IsDefault);

/// <param name="Key">The program's path, or a fixed name for system sounds.</param>
/// <param name="Path">Empty for system sounds and when Windows does not tell.</param>
public sealed record AudioApp(string Key, string Name, string Path, int Volume, bool IsMuted);

public sealed record AudioSnapshot(IReadOnlyList<AudioDevice> Devices, IReadOnlyList<AudioApp> Apps);

/// <summary>
/// Playback and recording devices, and the volume of each app. Works in the
/// background and gets fresh objects from Windows each time, so it keeps no state.
/// </summary>
public static class AudioMixer
{
    private const string SystemSounds = "System sounds";

    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public static Task<AudioSnapshot> ReadAsync() => Task.Run(() =>
    {
        IMMDeviceEnumerator enumerator = CreateEnumerator();
        List<AudioDevice> devices = GetDevices(enumerator, Render).Concat(GetDevices(enumerator, Capture)).ToList();

        var apps = new Dictionary<string, AudioApp>(StringComparer.OrdinalIgnoreCase);
        ForEachSession(enumerator, (key, path, volume) =>
        {
            volume.GetMasterVolume(out float level);
            volume.GetMute(out bool muted);
            int percent = (int)Math.Round(level * 100);

            // An app can have several sessions, for example one per device.
            apps[key] = apps.TryGetValue(key, out AudioApp? other)
                ? other with { Volume = Math.Max(other.Volume, percent), IsMuted = other.IsMuted && muted }
                : new AudioApp(key, GetName(key, path), path, percent, muted);
        });

        return new AudioSnapshot(
            devices,
            apps.Values.OrderBy(a => a.Key == SystemSounds).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
    });

    /// <summary>Changes every session of an app; leave out what must stay the same.</summary>
    public static Task SetAppAsync(string key, int? percent, bool? muted) => Task.Run(() =>
        ForEachSession(CreateEnumerator(), (found, _, volume) =>
        {
            if (!found.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (percent is { } value)
            {
                volume.SetMasterVolume(Math.Clamp(value, 0, 100) / 100f, IntPtr.Zero);
            }

            if (muted is { } mute)
            {
                volume.SetMute(mute, IntPtr.Zero);
            }
        }));

    /// <summary>
    /// Makes a device the default. A separate device chosen for calls stays as it is.
    /// Throws when this version of Windows no longer has the undocumented interface.
    /// </summary>
    public static Task SetDefaultAsync(AudioDevice device) => Task.Run(() =>
    {
        IMMDeviceEnumerator enumerator = CreateEnumerator();
        int flow = device.IsInput ? Capture : Render;
        bool sameForCalls = GetDefaultId(enumerator, flow, RoleCommunications) == GetDefaultId(enumerator, flow, RoleMultimedia);

        IPolicyConfig policy = CreatePolicyConfig();
        policy.SetDefaultEndpoint(device.Id, RoleConsole);
        policy.SetDefaultEndpoint(device.Id, RoleMultimedia);
        if (sameForCalls)
        {
            policy.SetDefaultEndpoint(device.Id, RoleCommunications);
        }

        if (GetDefaultId(enumerator, flow, RoleMultimedia) != device.Id)
        {
            throw new InvalidOperationException("Windows kept the old default device.");
        }
    });

    private static IEnumerable<AudioDevice> GetDevices(IMMDeviceEnumerator enumerator, int flow)
    {
        string? defaultId = GetDefaultId(enumerator, flow, RoleMultimedia);
        return GetActive(enumerator, flow)
            .Select(device =>
            {
                device.GetId(out string id);
                return new AudioDevice(id, CoreAudio.GetName(device), flow == Capture, id == defaultId);
            })
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    private static List<IMMDevice> GetActive(IMMDeviceEnumerator enumerator, int flow)
    {
        enumerator.EnumAudioEndpoints(flow, StateActive, out IMMDeviceCollection found);
        found.GetCount(out int count);
        var devices = new List<IMMDevice>(count);
        for (int i = 0; i < count; i++)
        {
            found.Item(i, out IMMDevice device);
            devices.Add(device);
        }

        return devices;
    }

    private static string? GetDefaultId(IMMDeviceEnumerator enumerator, int flow, int role)
    {
        if (enumerator.GetDefaultAudioEndpoint(flow, role, out IMMDevice? device) != 0 || device is null)
        {
            return null;
        }

        device.GetId(out string id);
        return id;
    }

    /// <summary>All playback devices, because Windows can send an app to another one than the default.</summary>
    private static void ForEachSession(IMMDeviceEnumerator enumerator, Action<string, string, ISimpleAudioVolume> action)
    {
        foreach (IMMDevice device in GetActive(enumerator, Render))
        {
            try
            {
                Activate<IAudioSessionManager2>(device).GetSessionEnumerator(out IAudioSessionEnumerator sessions);
                sessions.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    sessions.GetSession(i, out object session);
                    var control = (IAudioSessionControl2)session;
                    control.GetState(out int state);
                    if (state == SessionExpired)
                    {
                        continue;
                    }

                    if (control.IsSystemSoundsSession() == 0)
                    {
                        action(SystemSounds, string.Empty, (ISimpleAudioVolume)session);
                        continue;
                    }

                    control.GetProcessId(out int process);
                    string path = GetPath(process);
                    action(path.Length > 0 ? path : GetProcessName(process), path, (ISimpleAudioVolume)session);
                }
            }
            catch (COMException ex)
            {
                // Unplugged meanwhile, or in exclusive use. The other devices still count.
                FileLogger.Debug($"Audio: could not read the apps of a device (0x{ex.HResult:X8}).");
            }
        }
    }

    private static string GetName(string key, string path) => path.Length == 0 ? key : Names.GetOrAdd(path, static file =>
    {
        try
        {
            if (FileVersionInfo.GetVersionInfo(file).FileDescription is { } name && !string.IsNullOrWhiteSpace(name))
            {
                return name.Trim();
            }
        }
        catch (FileNotFoundException)
        {
            // Replaced by an update while it was running.
        }

        return Path.GetFileNameWithoutExtension(file);
    });

    /// <summary>For services, which keep their path from normal programs.</summary>
    private static string GetProcessName(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "Unknown app";
        }
    }

    private static string GetPath(int processId)
    {
        const int QueryLimitedInformation = 0x1000;
        IntPtr process = OpenProcess(QueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : string.Empty;
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(int access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
}
