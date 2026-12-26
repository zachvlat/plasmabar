using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PlasmaBar.Session;

public sealed partial class VirtualDesktop(Guid id) : ObservableObject
{
    public Guid Id { get; } = id;

    [ObservableProperty] private int _number;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private bool _isCurrent;
}

/// <summary>
/// Windows' own virtual desktops. Explorer provides them, so they do not exist
/// while PlasmaBar is the shell. The list comes from the registry. Windows has no
/// public functions to change it, so this presses the standard shortcuts instead.
/// </summary>
public sealed partial class VirtualDesktops : ObservableObject, IDisposable
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
    private const byte KeyControl = 0x11;
    private const byte KeyWin = 0x5B;
    private const byte KeyLeft = 0x25;
    private const byte KeyRight = 0x27;
    private const byte KeyF4 = 0x73;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly AutoResetEvent _changed = new(false);

    // One change at a time: each one starts from where the last one ended.
    private readonly SemaphoreSlim _busy = new(1);
    private readonly RegistryKey? _key;
    private readonly RegisteredWaitHandle? _wait;

    public VirtualDesktops()
    {
        IsAvailable = ShellMode.IsExplorerTheShell();
        if (!IsAvailable)
        {
            return;
        }

        _key = Registry.CurrentUser.OpenSubKey(KeyPath);
        Read();
        if (_key is not null)
        {
            Watch();
            _wait = ThreadPool.RegisterWaitForSingleObject(_changed, (_, _) =>
            {
                Watch();
                _dispatcher.BeginInvoke(Read);
            }, null, Timeout.Infinite, executeOnlyOnce: false);
        }
    }

    public bool IsAvailable { get; }

    public ObservableCollection<VirtualDesktop> Items { get; } = new();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Switch(VirtualDesktop desktop) => RunAsync(() => GoToAsync(desktop.Id));

    /// <summary>Adds a desktop at the end and goes there.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Create() => RunAsync(async () =>
    {
        int count = Items.Count;
        Press((byte)'D');
        return await WaitForAsync(() => Items.Count > count);
    });

    /// <summary>Removes a desktop. Windows moves its windows to the one next to it.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Delete(VirtualDesktop desktop) => RunAsync(async () =>
    {
        if (Items.Count < 2 || Items.All(d => d.Id != desktop.Id))
        {
            return true;
        }

        // The shortcut removes the current desktop, so be sure to be on the right one.
        Guid? before = Current?.Id;
        if (!await GoToAsync(desktop.Id))
        {
            return false;
        }

        Press(KeyF4);
        bool deleted = await WaitForAsync(() => Items.All(d => d.Id != desktop.Id));
        if (deleted && before is { } id && id != desktop.Id)
        {
            await GoToAsync(id);
        }

        return deleted;
    });

    private VirtualDesktop? Current => Items.FirstOrDefault(d => d.IsCurrent);

    private async Task RunAsync(Func<Task<bool>> change)
    {
        await _busy.WaitAsync();
        try
        {
            if (!await change())
            {
                FileLogger.Warn("Virtual desktops: Windows did not react to the shortcut.");
            }
        }
        finally
        {
            _busy.Release();
        }
    }

    private async Task<bool> GoToAsync(Guid id)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int from = Items.ToList().FindIndex(d => d.IsCurrent);
            int to = Items.ToList().FindIndex(d => d.Id == id);
            if (to < 0 || from < 0)
            {
                return false;
            }

            if (from != to)
            {
                Press(to > from ? KeyRight : KeyLeft, Math.Abs(to - from));
            }

            if (await WaitForAsync(() => Current?.Id == id))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> WaitForAsync(Func<bool> done)
    {
        for (int i = 0; i < 40; i++)
        {
            Read();
            if (done())
            {
                return true;
            }

            await Task.Delay(25);
        }

        return false;
    }

    private void Read()
    {
        Guid[] ids = ToGuids(_key?.GetValue("VirtualDesktopIDs"));
        if (ids.Length == 0)
        {
            // Windows lists nothing until a second desktop has existed.
            ids = [Guid.Empty];
        }

        Guid current = ToGuids(_key?.GetValue("CurrentVirtualDesktop")).FirstOrDefault(ids[0]);

        // Keep existing entries, so that buttons do not flicker.
        foreach (VirtualDesktop gone in Items.Where(d => !ids.Contains(d.Id)).ToList())
        {
            Items.Remove(gone);
        }

        for (int i = 0; i < ids.Length; i++)
        {
            int index = Items.ToList().FindIndex(d => d.Id == ids[i]);
            if (index < 0)
            {
                Items.Insert(i, new VirtualDesktop(ids[i]));
            }
            else if (index != i)
            {
                Items.Move(index, i);
            }

            using RegistryKey? details = _key?.OpenSubKey($@"Desktops\{ids[i]:B}");
            Items[i].Number = i + 1;
            Items[i].Name = details?.GetValue("Name") is string { Length: > 0 } name ? name : $"Desktop {i + 1}";
            Items[i].IsCurrent = ids[i] == current;
        }
    }

    private static Guid[] ToGuids(object? value) =>
        value is byte[] bytes ? bytes.Chunk(16).Where(c => c.Length == 16).Select(c => new Guid(c)).ToArray() : [];

    private void Watch()
    {
        const int NameChanged = 1, ValueChanged = 4, AnyThread = 0x10000000;
        try
        {
            _ = RegNotifyChangeKeyValue(
                _key!.Handle, true, NameChanged | ValueChanged | AnyThread, _changed.SafeWaitHandle, true);
        }
        catch (ObjectDisposedException)
        {
            // PlasmaBar is closing.
        }
    }

    /// <summary>Presses Ctrl+Win+key.</summary>
    private static void Press(byte key, int times = 1)
    {
        const uint Extended = 1, Up = 2;
        uint flags = key is KeyLeft or KeyRight ? Extended : 0;

        keybd_event(KeyControl, 0, 0, 0);
        keybd_event(KeyWin, 0, Extended, 0);
        for (int i = 0; i < times; i++)
        {
            keybd_event(key, 0, flags, 0);
            keybd_event(key, 0, flags | Up, 0);
        }

        keybd_event(KeyWin, 0, Extended | Up, 0);
        keybd_event(KeyControl, 0, Up, 0);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _key?.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(
        SafeRegistryHandle key, bool subtree, int filter, SafeWaitHandle changed, bool asynchronous);
}
