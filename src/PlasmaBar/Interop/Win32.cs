using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;

namespace PlasmaBar.Interop;

/// <summary>
/// Win32 calls used by the task-preview host that are not already surfaced by
/// ManagedShell. Kept intentionally small.
/// </summary>
internal static class Win32
{
    public const int WS_POPUP = unchecked((int)0x80000000);

    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public const int SWP_NOZORDER = 0x0004;
    public const int SWP_NOACTIVATE = 0x0010;
    public const int SWP_NOOWNERZORDER = 0x0200;

    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;

    private const int WM_PAINT = 0x000F;
    private const int WM_ERASEBKGND = 0x0014;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_NCDESTROY = 0x0082;

    private const int MA_NOACTIVATE = 3;
    private const uint CS_HREDRAW = 0x0002;
    private const uint CS_VREDRAW = 0x0001;
    private const int GWLP_USERDATA = -21;
    private const int IDC_HAND = 32649;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private const string ThumbnailClassName = "PlasmaBarThumbnailHost";

    private static readonly WndProc ThumbnailWndProcDelegate = ThumbnailWndProc;
    private static bool _thumbnailClassRegistered;
    private static IntPtr _thumbnailBrush;
    private static int _thumbnailColor = -1;

    public delegate IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;

        public int Height => Bottom - Top;

        public bool Contains(int x, int y) =>
            x >= Left && x < Right && y >= Top && y < Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr Hdc;
        public int Erase;
        public Rect Paint;
        public int Restore;
        public int IncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public int Size;
        public uint Style;
        public WndProc WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowEx(
        int exStyle,
        string className,
        string? windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        int flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorName);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintStruct paint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct paint);

    [DllImport("user32.dll")]
    private static extern bool FillRect(IntPtr hdc, ref Rect rect, IntPtr brush);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int color);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    /// <summary>
    /// Creates the small top-level popup HWND that a DWM thumbnail is drawn
    /// into. DWM only accepts a top-level destination window, so the popup is
    /// owned by the preview window and positioned over the card's thumbnail
    /// slot. It is painted with <paramref name="backgroundColor"/> while the
    /// thumbnail is fading in, and it forwards left clicks to
    /// <paramref name="userData"/> (a GCHandle to the owning host) because
    /// mouse input over the popup never reaches WPF.
    /// </summary>
    public static IntPtr CreateThumbnailWindow(IntPtr owner, Color backgroundColor, IntPtr userData)
    {
        EnsureThumbnailClass();
        SetThumbnailBackground(backgroundColor);

        IntPtr hwnd = CreateWindowEx(
            WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
            ThumbnailClassName,
            string.Empty,
            WS_POPUP,
            0,
            0,
            1,
            1,
            owner,
            IntPtr.Zero,
            GetModuleHandle(null),
            IntPtr.Zero);

        if (hwnd != IntPtr.Zero)
        {
            _ = SetWindowLongPtr(hwnd, GWLP_USERDATA, userData);
        }

        return hwnd;
    }

    public static void ShowThumbnailWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            _ = ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        }
    }

    public static void HideThumbnailWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            _ = ShowWindow(hwnd, SW_HIDE);
        }
    }

    public static void SetThumbnailBackground(Color color)
    {
        int colorRef = color.R | (color.G << 8) | (color.B << 16);

        if (colorRef == _thumbnailColor)
        {
            return;
        }

        _thumbnailColor = colorRef;

        if (_thumbnailBrush != IntPtr.Zero)
        {
            _ = DeleteObject(_thumbnailBrush);
            _thumbnailBrush = IntPtr.Zero;
        }
    }

    /// <summary>Physical rectangle of a window, or an empty rect when hidden.</summary>
    public static Rect GetWindowBounds(IntPtr hwnd)
    {
        return GetWindowRect(hwnd, out Rect rect)
            ? rect
            : default;
    }

    /// <summary>Scaling of a monitor, for example 1.25.</summary>
    public static double GetMonitorScale(IntPtr monitor) =>
        GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    /// <summary>Physical work area of the monitor that contains the window.</summary>
    public static Rect GetMonitorWorkArea(IntPtr hwnd)
    {
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };

        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)
            ? info.Work
            : default;
    }

    private static void EnsureThumbnailClass()
    {
        if (_thumbnailClassRegistered)
        {
            return;
        }

        var windowClass = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Style = CS_HREDRAW | CS_VREDRAW,
            WindowProc = ThumbnailWndProcDelegate,
            Instance = GetModuleHandle(null),
            Cursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_HAND),
            ClassName = ThumbnailClassName
        };

        _ = RegisterClassEx(ref windowClass);
        _thumbnailClassRegistered = true;
    }

    private static IntPtr ThumbnailWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case WM_MOUSEACTIVATE:
                    return new IntPtr(MA_NOACTIVATE);

                case WM_LBUTTONUP:
                {
                    IntPtr data = GetWindowLongPtr(hwnd, GWLP_USERDATA);

                    if (data != IntPtr.Zero &&
                        GCHandle.FromIntPtr(data).Target is ThumbnailHost host)
                    {
                        host.NotifyClicked();
                    }

                    return IntPtr.Zero;
                }

                case WM_ERASEBKGND:
                    PaintBackground(hwnd, wParam);
                    return new IntPtr(1);

                case WM_PAINT:
                {
                    IntPtr hdc = BeginPaint(hwnd, out PaintStruct paint);

                    if (hdc != IntPtr.Zero)
                    {
                        PaintBackground(hwnd, hdc);
                    }

                    _ = EndPaint(hwnd, ref paint);
                    return IntPtr.Zero;
                }

                case WM_NCDESTROY:
                {
                    IntPtr data = GetWindowLongPtr(hwnd, GWLP_USERDATA);

                    if (data != IntPtr.Zero)
                    {
                        _ = SetWindowLongPtr(hwnd, GWLP_USERDATA, IntPtr.Zero);
                        (GCHandle.FromIntPtr(data).Target as ThumbnailHost)?.OnWindowDestroyed();
                    }

                    break;
                }
            }
        }
        catch (Exception ex)
        {
            // A window procedure must never let an exception escape.
            FileLogger.Warn("Preview: thumbnail host window procedure failed.", ex);
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static void PaintBackground(IntPtr hwnd, IntPtr hdc)
    {
        if (hdc == IntPtr.Zero || !GetClientRect(hwnd, out Rect client))
        {
            return;
        }

        if (_thumbnailBrush == IntPtr.Zero)
        {
            _thumbnailBrush = _thumbnailColor < 0
                ? CreateSolidBrush(0x00141619)
                : CreateSolidBrush(_thumbnailColor);
        }

        _ = FillRect(hdc, ref client, _thumbnailBrush);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
