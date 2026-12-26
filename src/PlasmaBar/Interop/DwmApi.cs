using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PlasmaBar.Interop;

/// <summary>
/// The small slice of the Desktop Window Manager API that the task previews
/// need. ManagedShell ships its own copy of these declarations, but keeping
/// them here makes the thumbnail lifetime and return values explicit.
/// </summary>
internal static class DwmApi
{
    public const int DWM_TNP_RECTDESTINATION = 0x00000001;
    public const int DWM_TNP_RECTSOURCE = 0x00000002;
    public const int DWM_TNP_OPACITY = 0x00000004;
    public const int DWM_TNP_VISIBLE = 0x00000008;
    public const int DWM_TNP_SOURCECLIENTAREAONLY = 0x00000010;

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    /// <summary>Dark title bar with light text, or the other way round.</summary>
    public static void MatchTitleBarToTheme(Window window)
    {
        bool lightText = window.TryFindResource("TextBrush") is SolidColorBrush { Color.G: > 127 };
        int dark = lightText ? 1 : 0;
        _ = DwmSetWindowAttribute(
            new WindowInteropHelper(window).Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public NativeRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public int Width => Right - Left;

        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ThumbnailProperties
    {
        public int Flags;
        public NativeRect Destination;
        public NativeRect Source;

        /// <summary>0-255.</summary>
        public byte Opacity;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Visible;

        [MarshalAs(UnmanagedType.Bool)]
        public bool SourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")]
    public static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    public static extern int DwmUnregisterThumbnail(IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    public static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out NativeSize size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeSize
    {
        public int Width;
        public int Height;
    }

    /// <summary>
    /// Windows 11 rounds top-level windows itself, which lets the preview look
    /// like the other Breeze popups even though it cannot use WPF transparency
    /// (transparent windows cannot host a DWM thumbnail child).
    /// </summary>
    public static void TrySetRoundedCorners(IntPtr hwnd)
    {
        int preference = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
    }
}
