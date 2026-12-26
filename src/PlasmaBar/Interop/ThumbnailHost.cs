using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace PlasmaBar.Interop;

/// <summary>
/// Hosts one live DWM thumbnail. DWM only accepts a top-level destination
/// window, so this element reserves the thumbnail slot in the WPF layout and
/// owns a small borderless popup window that is positioned over that slot in
/// screen space. The popup is owned by the preview window, never activates, and
/// forwards clicks to WPF. The opacity property is animated for the preview's
/// fade-in.
/// </summary>
public sealed class ThumbnailHost : FrameworkElement
{
    private IntPtr _hwnd;
    private IntPtr _thumbnail;
    private IntPtr _source;
    private IntPtr _ownerHwnd;
    private GCHandle _selfHandle;
    private ScrollViewer? _scrollViewer;
    private bool _updateFailedLogged;

    private int _clipLeft;
    private int _clipTop;
    private int _clipWidth;
    private int _clipHeight;
    private int _elementLeft;
    private int _elementTop;
    private int _elementWidth;
    private int _elementHeight;
    private bool _shown;

    public static readonly DependencyProperty SourceHandleProperty =
        DependencyProperty.Register(
            nameof(SourceHandle),
            typeof(IntPtr),
            typeof(ThumbnailHost),
            new FrameworkPropertyMetadata(IntPtr.Zero, OnSourceHandleChanged));

    public static readonly DependencyProperty ThumbnailOpacityProperty =
        DependencyProperty.Register(
            nameof(ThumbnailOpacity),
            typeof(double),
            typeof(ThumbnailHost),
            new FrameworkPropertyMetadata(1.0, OnThumbnailOpacityChanged));

    public ThumbnailHost()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        LayoutUpdated += OnLayoutUpdated;
    }

    /// <summary>The HWND whose live client area should be shown.</summary>
    public IntPtr SourceHandle
    {
        get => (IntPtr)GetValue(SourceHandleProperty);
        set => SetValue(SourceHandleProperty, value);
    }

    /// <summary>0-1 opacity applied to the DWM thumbnail itself.</summary>
    public double ThumbnailOpacity
    {
        get => (double)GetValue(ThumbnailOpacityProperty);
        set => SetValue(ThumbnailOpacityProperty, value);
    }

    /// <summary>
    /// Raised when the thumbnail itself is clicked. Mouse input over the popup
    /// HWND does not reach WPF, so the popup window forwards left clicks.
    /// </summary>
    public event EventHandler? Clicked;

    internal void NotifyClicked() => Clicked?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Repositions the popup over this element. Called by the preview window
    /// whenever it moves or resizes; scrolling and layout changes are handled by
    /// the element itself.
    /// </summary>
    public void SyncPlacement()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!IsVisible || ActualWidth < 1 || ActualHeight < 1)
        {
            HideWindow();
            return;
        }

        Point topLeft = PointToScreen(new Point(0, 0));
        Point bottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));

        double left = topLeft.X;
        double top = topLeft.Y;
        double right = bottomRight.X;
        double bottom = bottomRight.Y;

        // Thumbnails must not paint over the rest of the preview when a card
        // scrolls out of the viewport, so clip to the ScrollViewer as well.
        if (_scrollViewer is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 })
        {
            Point scrollTopLeft = _scrollViewer.PointToScreen(new Point(0, 0));
            Point scrollBottomRight = _scrollViewer.PointToScreen(
                new Point(_scrollViewer.ActualWidth, _scrollViewer.ActualHeight));

            left = Math.Max(left, scrollTopLeft.X);
            top = Math.Max(top, scrollTopLeft.Y);
            right = Math.Min(right, scrollBottomRight.X);
            bottom = Math.Min(bottom, scrollBottomRight.Y);
        }

        Win32.Rect owner = Win32.GetWindowBounds(_ownerHwnd);

        if (owner.Width > 0 && owner.Height > 0)
        {
            left = Math.Max(left, owner.Left);
            top = Math.Max(top, owner.Top);
            right = Math.Min(right, owner.Right);
            bottom = Math.Min(bottom, owner.Bottom);
        }

        int elementLeft = (int)Math.Round(topLeft.X);
        int elementTop = (int)Math.Round(topLeft.Y);
        int elementWidth = Math.Max(1, (int)Math.Round(bottomRight.X - topLeft.X));
        int elementHeight = Math.Max(1, (int)Math.Round(bottomRight.Y - topLeft.Y));

        int x = (int)Math.Round(left);
        int y = (int)Math.Round(top);
        int width = (int)Math.Round(right - left);
        int height = (int)Math.Round(bottom - top);

        if (width < 1 || height < 1)
        {
            HideWindow();
            return;
        }

        if (_shown &&
            x == _clipLeft &&
            y == _clipTop &&
            width == _clipWidth &&
            height == _clipHeight &&
            elementLeft == _elementLeft &&
            elementTop == _elementTop &&
            elementWidth == _elementWidth &&
            elementHeight == _elementHeight)
        {
            return;
        }

        _clipLeft = x;
        _clipTop = y;
        _clipWidth = width;
        _clipHeight = height;
        _elementLeft = elementLeft;
        _elementTop = elementTop;
        _elementWidth = elementWidth;
        _elementHeight = elementHeight;

        _ = Win32.SetWindowPos(
            _hwnd,
            IntPtr.Zero,
            x,
            y,
            width,
            height,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);

        Win32.ShowThumbnailWindow(_hwnd);
        _shown = true;
        UpdateThumbnail();
    }

    private void HideWindow()
    {
        if (!_shown)
        {
            return;
        }

        _shown = false;
        Win32.HideThumbnailWindow(_hwnd);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Window? window = Window.GetWindow(this);

        if (window is null)
        {
            return;
        }

        _ownerHwnd = new WindowInteropHelper(window).Handle;

        if (_ownerHwnd == IntPtr.Zero)
        {
            return;
        }

        _scrollViewer = FindAncestor<ScrollViewer>(this);

        if (_scrollViewer is not null)
        {
            _scrollViewer.ScrollChanged += OnScrollChanged;
        }

        if (_hwnd == IntPtr.Zero)
        {
            CreateThumbnailWindow();
        }

        SyncPlacement();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_scrollViewer is not null)
        {
            _scrollViewer.ScrollChanged -= OnScrollChanged;
            _scrollViewer = null;
        }

        DestroyThumbnailWindow();
    }

    private void OnLayoutUpdated(object? sender, EventArgs e) => SyncPlacement();

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => SyncPlacement();

    private void CreateThumbnailWindow()
    {
        _selfHandle = GCHandle.Alloc(this);
        Color background = ResolveBackground();

        try
        {
            _hwnd = Win32.CreateThumbnailWindow(
                _ownerHwnd,
                background,
                GCHandle.ToIntPtr(_selfHandle));
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Preview: thumbnail popup creation failed.", ex);
            _hwnd = IntPtr.Zero;
        }

        if (_hwnd == IntPtr.Zero)
        {
            FileLogger.Warn(
                $"Preview: could not create the thumbnail popup window " +
                $"(error {Marshal.GetLastWin32Error()}).");

            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }

            return;
        }

        RegisterThumbnail();
    }

    private void DestroyThumbnailWindow()
    {
        UnregisterThumbnail();

        if (_hwnd != IntPtr.Zero)
        {
            // Calls OnWindowDestroyed before it returns.
            _ = Win32.DestroyWindow(_hwnd);
        }
    }

    /// <summary>
    /// The popup window is gone, closed by us or together with its owner. The handle
    /// must be freed through the field: a copy does not know that it was freed, and
    /// freeing it twice makes .NET give it to two owners, which corrupts memory.
    /// </summary>
    internal void OnWindowDestroyed()
    {
        _hwnd = IntPtr.Zero;
        _shown = false;

        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }
    }

    private static void OnSourceHandleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ThumbnailHost host && host._hwnd != IntPtr.Zero)
        {
            host.RegisterThumbnail();
        }
    }

    private static void OnThumbnailOpacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ThumbnailHost host)
        {
            host.UpdateThumbnail();
        }
    }

    private static Color ResolveBackground()
    {
        // The popup window cannot show the WPF border behind it, so paint the
        // same theme color into it while the thumbnail fades in.
        if (Application.Current?.TryFindResource("PreviewThumbnailBackgroundBrush") is SolidColorBrush brush)
        {
            return brush.Color;
        }

        return Color.FromRgb(0x14, 0x16, 0x19);
    }

    private void RegisterThumbnail()
    {
        UnregisterThumbnail();

        IntPtr source = SourceHandle;

        if (_hwnd == IntPtr.Zero || source == IntPtr.Zero || !Win32.IsWindow(source))
        {
            return;
        }

        int result = DwmApi.DwmRegisterThumbnail(_hwnd, source, out IntPtr thumbnail);

        if (result != 0 || thumbnail == IntPtr.Zero)
        {
            FileLogger.Warn(
                $"Preview: DwmRegisterThumbnail failed for HWND 0x{source.ToInt64():X} " +
                $"(result 0x{result:X8}).");
            return;
        }

        _thumbnail = thumbnail;
        _source = source;
        _updateFailedLogged = false;
        UpdateThumbnail();
    }

    private void UnregisterThumbnail()
    {
        if (_thumbnail == IntPtr.Zero)
        {
            return;
        }

        _ = DwmApi.DwmUnregisterThumbnail(_thumbnail);
        _thumbnail = IntPtr.Zero;
        _source = IntPtr.Zero;
    }

    private void UpdateThumbnail()
    {
        if (_thumbnail == IntPtr.Zero || _hwnd == IntPtr.Zero)
        {
            return;
        }

        if (_elementWidth <= 0 || _elementHeight <= 0)
        {
            return;
        }

        // Fit the window's aspect ratio inside the card rather than stretching
        // it. The painted background shows through the letterbox.
        var destination = new DwmApi.NativeRect(0, 0, _elementWidth, _elementHeight);

        if (DwmApi.DwmQueryThumbnailSourceSize(_thumbnail, out DwmApi.NativeSize sourceSize) == 0 &&
            sourceSize.Width > 0 &&
            sourceSize.Height > 0)
        {
            double scale = Math.Min(
                (double)_elementWidth / sourceSize.Width,
                (double)_elementHeight / sourceSize.Height);

            int width = Math.Max(1, (int)Math.Round(sourceSize.Width * scale));
            int height = Math.Max(1, (int)Math.Round(sourceSize.Height * scale));
            int left = (_elementWidth - width) / 2;
            int top = (_elementHeight - height) / 2;

            destination = new DwmApi.NativeRect(left, top, left + width, top + height);
        }

        // The popup only covers the visible part of the slot when a scrolled
        // card is partially clipped; shift the thumbnail accordingly.
        int offsetX = _elementLeft - _clipLeft;
        int offsetY = _elementTop - _clipTop;

        destination = new DwmApi.NativeRect(
            destination.Left + offsetX,
            destination.Top + offsetY,
            destination.Right + offsetX,
            destination.Bottom + offsetY);

        double opacity = Math.Clamp(ThumbnailOpacity, 0.0, 1.0);

        var properties = new DwmApi.ThumbnailProperties
        {
            Flags = DwmApi.DWM_TNP_RECTDESTINATION |
                    DwmApi.DWM_TNP_VISIBLE |
                    DwmApi.DWM_TNP_OPACITY |
                    DwmApi.DWM_TNP_SOURCECLIENTAREAONLY,
            Destination = destination,
            Opacity = (byte)Math.Round(opacity * 255.0),
            Visible = true,
            SourceClientAreaOnly = true
        };

        int result = DwmApi.DwmUpdateThumbnailProperties(_thumbnail, ref properties);

        if (result != 0 && !_updateFailedLogged)
        {
            _updateFailedLogged = true;
            FileLogger.Warn(
                $"Preview: DwmUpdateThumbnailProperties failed for HWND 0x{_source.ToInt64():X} " +
                $"(result 0x{result:X8}).");
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
