using System.Windows.Interop;
using ManagedShell.Interop;

namespace PlasmaBar.Session;

/// <summary>
/// The Windows-key shortcuts that Explorer normally provides. Next to Explorer only
/// the tap of the key itself is used, because the others are already taken.
/// </summary>
internal sealed class ShellHotKeys : IDisposable
{
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly HwndSource _window = new(new HwndSourceParameters("PlasmaBar hotkeys")
    {
        ParentWindow = new IntPtr(-3), // HWND_MESSAGE

        // The default style is visible, and Windows would give it the focus when
        // another PlasmaBar window closes.
        WindowStyle = 0,
        ExtendedWindowStyle = (int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE
    });

    private readonly List<Action> _actions = new();
    private readonly bool _canSignal;
    private WinKeyHook? _winKey;

    public ShellHotKeys(Action winKeyTapped)
    {
        _window.AddHook(WndProc);
        _canSignal = Register(ModWin | ModNoRepeat, WinKeyHook.SignalKey, winKeyTapped);
    }

    /// <summary>Whether a tap of the Windows key counts as a shortcut.</summary>
    public bool WinKeyTap
    {
        get => _winKey is not null;
        set
        {
            // Without the signal, taps would be swallowed and open nothing at all.
            value &= _canSignal;
            if (value != WinKeyTap)
            {
                _winKey?.Dispose();
                _winKey = value ? new WinKeyHook() : null;
            }
        }
    }

    public void Add(char key, Action action) => Register(ModWin, key, action);

    /// <summary>A key that works on its own and repeats while held, such as volume up.</summary>
    public void AddRepeating(uint key, Action action) => Register(0, key, action);

    private bool Register(uint modifiers, uint key, Action action)
    {
        if (NativeMethods.RegisterHotKey(_window.Handle, _actions.Count, modifiers, key))
        {
            _actions.Add(action);
            return true;
        }

        FileLogger.Warn($"Another program already uses the shortcut for key 0x{key:X2}.");
        return false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)NativeMethods.WM.HOTKEY && (int)wParam < _actions.Count)
        {
            handled = true;
            _actions[(int)wParam]();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        WinKeyTap = false;
        for (int id = 0; id < _actions.Count; id++)
        {
            _ = NativeMethods.UnregisterHotKey(_window.Handle, id);
        }

        _window.Dispose();
    }
}
