using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using PlasmaBar.Interop;

namespace PlasmaBar.Panel;

/// <summary>
/// Enforces "only one panel popup is open at a time" and dismisses the current
/// popup on Esc or on a click outside it. Popups call <see cref="Opened"/> when
/// shown and <see cref="Closed"/> from their Closed handler.
/// </summary>
public sealed class PopupCoordinator : IDisposable
{
    private static readonly Lazy<PopupCoordinator> LazyInstance =
        new(() => new PopupCoordinator());

    private readonly EscapeKeyHook _escapeHook = new();
    private readonly MouseDownHook _mouseHook = new();
    private Action? _closeCurrent;
    private Func<Rect>? _currentBounds;
    private Func<Rect>? _anchorBounds;
    private bool _disposed;

    private PopupCoordinator()
    {
        _escapeHook.EscapePressed += OnEscapePressed;
        _mouseHook.MouseDown += OnMouseDown;
    }

    public static PopupCoordinator Instance => LazyInstance.Value;

    /// <summary>
    /// Registers the popup that is now open. <paramref name="close"/> must
    /// idempotently close it; <paramref name="bounds"/> returns the popup's
    /// current physical screen rectangle for outside-click testing. Clicks on
    /// <paramref name="anchorBounds"/> (the toggle button that opened the popup)
    /// are not treated as outside clicks, so the button can toggle it shut.
    /// </summary>
    public void Opened(Action close, Func<Rect> bounds, Func<Rect>? anchorBounds = null)
    {
        if (_disposed)
        {
            return;
        }

        Action? previous = _closeCurrent;

        if (previous is not null && !ReferenceEquals(previous, close))
        {
            // Clear first so the previous popup's Closed handler does not
            // unregister the popup we are about to install.
            _closeCurrent = null;
            _currentBounds = null;
            _anchorBounds = null;
            previous();
        }

        _closeCurrent = close;
        _currentBounds = bounds;
        _anchorBounds = anchorBounds;
        _escapeHook.SetEnabled(true);
        _mouseHook.SetEnabled(true);
    }

    public void Closed(Action close)
    {
        if (ReferenceEquals(_closeCurrent, close))
        {
            _closeCurrent = null;
            _currentBounds = null;
            _anchorBounds = null;
        }

        if (_closeCurrent is null)
        {
            _escapeHook.SetEnabled(false);
            _mouseHook.SetEnabled(false);
        }
    }

    /// <summary>Physical screen bounds of a popup's content, for hit testing.</summary>
    public static Rect GetPopupBounds(Popup popup)
    {
        return popup.Child is FrameworkElement child
            ? GetElementBounds(child)
            : Rect.Empty;
    }

    /// <summary>Physical screen bounds of a visual element, for hit testing.</summary>
    public static Rect GetElementBounds(FrameworkElement element)
    {
        if (!element.IsVisible ||
            element.ActualWidth <= 0 ||
            element.ActualHeight <= 0)
        {
            return Rect.Empty;
        }

        Point origin = element.PointToScreen(new Point(0, 0));
        DpiScale dpi = VisualTreeHelper.GetDpi(element);

        return new Rect(
            origin.X,
            origin.Y,
            element.ActualWidth * dpi.DpiScaleX,
            element.ActualHeight * dpi.DpiScaleY);
    }

    private void OnEscapePressed()
    {
        CloseFromInput();
    }

    private void OnMouseDown(int x, int y)
    {
        Rect? bounds = _currentBounds?.Invoke();
        Rect? anchor = _anchorBounds?.Invoke();

        if (bounds is { } rect && rect.Contains(x, y))
        {
            return;
        }

        if (anchor is { } anchorRect && anchorRect.Contains(x, y))
        {
            return;
        }

        CloseFromInput();
    }

    private void CloseFromInput()
    {
        Action? close = _closeCurrent;

        if (close is null)
        {
            return;
        }

        // Let the click or key press finish routing first. When the same click
        // lands on a popup's toggle button, that button closes the popup itself
        // and this deferred close becomes a no-op instead of fighting it.
        Application.Current?.Dispatcher.BeginInvoke(
            new Action(close),
            DispatcherPriority.Input);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _closeCurrent = null;
        _currentBounds = null;
        _escapeHook.EscapePressed -= OnEscapePressed;
        _mouseHook.MouseDown -= OnMouseDown;
        _escapeHook.Dispose();
        _mouseHook.Dispose();
    }
}
