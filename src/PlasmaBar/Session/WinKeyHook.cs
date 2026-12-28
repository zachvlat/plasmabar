using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace PlasmaBar.Session;

/// <summary>
/// Detects the Windows key being tapped on its own, which RegisterHotKey cannot do.
/// It looks only at whether another key was pressed in between and stores nothing.
/// The hook has its own thread, so a busy panel never delays typing.
/// </summary>
internal sealed class WinKeyHook : IDisposable
{
    /// <summary>
    /// An unassigned key code pressed together with Win after a tap. The panel
    /// registers that as a hotkey, because Windows only lets a hotkey's receiver
    /// take keyboard focus. It also keeps Windows from opening its own Start or
    /// Search, which happens even without Explorer when Win is tapped alone.
    /// </summary>
    public const byte SignalKey = 0xE8;

    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int VkLeftWin = 0x5B;
    private const int VkRightWin = 0x5C;
    private const uint ExtendedKey = 0x0001;
    private const uint KeyUp = 0x0002;

    /// <summary>Marks the key events this class sends, so it does not react to them.</summary>
    private static readonly UIntPtr OwnInput = 0x504C4153;

    private readonly HookProc _callback;
    private readonly Dispatcher _dispatcher;
    private IntPtr _hook;
    private bool _otherKeyPressed;

    public WinKeyHook()
    {
        _callback = OnKey;

        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            _hook = SetWindowsHookEx(WhKeyboardLl, _callback, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero)
            {
                FileLogger.Warn($"The Windows key could not be hooked (error {Marshal.GetLastWin32Error()}).");
            }

            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
            _ = UnhookWindowsHookEx(_hook);
        })
        {
            IsBackground = true,
            Name = "Windows key"
        };
        thread.Start();
        _dispatcher = ready.Task.Result;
    }

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && Marshal.PtrToStructure<KeyInfo>(data) is var info && info.Extra != OwnInput)
        {
            int key = info.Key;
            bool down = message is WmKeyDown or WmSysKeyDown;

            if (key is VkLeftWin or VkRightWin)
            {
                // Ask Windows whether this is a repeat of a held key: the release is
                // never seen here when the screen was locked with Win+L.
                if (down && GetAsyncKeyState(key) >= 0)
                {
                    _otherKeyPressed = false;
                }
                else if (!down)
                {
                    if (!_otherKeyPressed)
                    {
                        // Hold this release back, and send it again after the signal.
                        _dispatcher.BeginInvoke(() =>
                        {
                            keybd_event(SignalKey, 0, 0, OwnInput);
                            keybd_event(SignalKey, 0, KeyUp, OwnInput);
                            keybd_event((byte)key, 0, ExtendedKey | KeyUp, OwnInput);
                        });
                        return 1;
                    }
                }
            }
            else if (down)
            {
                _otherKeyPressed = true;
            }
        }

        return CallNextHookEx(_hook, code, message, data);
    }

    public void Dispose() => _dispatcher.InvokeShutdown();

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInfo
    {
        public int Key;
        public int ScanCode;
        public int Flags;
        public int Time;
        public UIntPtr Extra;
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    /// <summary>Negative while the key is down. Inside the hook: before the current event.</summary>
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
