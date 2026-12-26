using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using PlasmaBar.Settings;

namespace PlasmaBar.Panel;

/// <summary>
/// Sizes, directions and positions that follow the panel's size and screen edge.
/// The applets read them as resources, so none of them knows about edges.
/// </summary>
public static class PanelLayout
{
    private const double PopupGap = 6;

    public static AppBarEdge Edge { get; private set; } = AppBarEdge.Bottom;

    public static bool IsVertical => Edge is AppBarEdge.Left or AppBarEdge.Right;

    /// <summary>The same edge as tray icon owners expect it.</summary>
    public static NativeMethods.ABEdge TrayEdge => Edge switch
    {
        AppBarEdge.Left => NativeMethods.ABEdge.ABE_LEFT,
        AppBarEdge.Top => NativeMethods.ABEdge.ABE_TOP,
        AppBarEdge.Right => NativeMethods.ABEdge.ABE_RIGHT,
        _ => NativeMethods.ABEdge.ABE_BOTTOM
    };

    /// <summary>Everything is drawn for a 44-pixel panel and scaled from there.</summary>
    public static void Apply(AppSettings settings)
    {
        Edge = settings.PanelEdge switch
        {
            PanelEdge.Left => AppBarEdge.Left,
            PanelEdge.Top => AppBarEdge.Top,
            PanelEdge.Right => AppBarEdge.Right,
            _ => AppBarEdge.Bottom
        };

        double size = settings.PanelHeight;
        double scale = size / 44;
        double item = size - 8;
        ResourceDictionary resources = Application.Current.Resources;

        // Sizes
        resources["PanelItemSize"] = item;
        resources["TaskIconSize"] = Math.Round(item * 2 / 3);
        resources["LauncherIconSize"] = Math.Round(18 * scale);
        resources["LauncherImageSize"] = Math.Round(item * 2 / 3);
        resources["ShowDesktopIconSize"] = Math.Round(16 * scale);
        resources["PanelGlyphSize"] = Math.Round(15 * scale);
        resources["TrayButtonSize"] = Math.Min(item, Math.Round(28 * scale));
        resources["TrayIconSize"] = Math.Clamp(Math.Round(18 * scale), 16, 22);
        resources["ClockTimeFontSize"] = Math.Clamp(12.5 * scale, 11.5, 16);
        resources["ClockDateFontSize"] = Math.Clamp(9 * scale, 9, 12);

        // Directions. NaN means "as long as the content".
        resources["PanelOrientation"] = IsVertical ? Orientation.Vertical : Orientation.Horizontal;
        resources["PanelStartDock"] = IsVertical ? Dock.Top : Dock.Left;
        resources["PanelEndDock"] = IsVertical ? Dock.Bottom : Dock.Right;
        resources["PanelContentMargin"] = Along(4, 2);
        resources["LongButtonWidth"] = IsVertical ? item : double.NaN;
        resources["LongButtonHeight"] = IsVertical ? double.NaN : item;
        resources["LongButtonPadding"] = IsVertical ? new Thickness(0, 8, 0, 8) : new Thickness(8, 0, 8, 0);
        resources["PanelAppletMargin"] = Along(2, 0);
        resources["PanelGlyphSpacing"] = IsVertical ? new Thickness(0, 10, 0, 0) : new Thickness(10, 0, 0, 0);
        SetSize(resources, "TaskButton", double.NaN, item);
        resources["TaskIconLength"] = item + 2;
        resources["TaskLabelLength"] = Math.Round(170 * scale);
        resources["TaskButtonMargin"] = IsVertical ? new Thickness(0, 0, 0, 2) : new Thickness(0, 0, 2, 0);
        SetSize(resources, "ShowDesktop", 26 * scale, item);
        SetSize(resources, "TrayExpander", 20 * scale, Math.Min(item, Math.Round(28 * scale)));

        // The line on a task button lies along the screen edge.
        SetSize(resources, "TaskIndicator", Math.Round(18 * scale), 3);
        resources["TaskIndicatorHorizontal"] = Edge switch
        {
            AppBarEdge.Left => HorizontalAlignment.Left,
            AppBarEdge.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };
        resources["TaskIndicatorVertical"] = Edge switch
        {
            AppBarEdge.Top => VerticalAlignment.Top,
            AppBarEdge.Bottom => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Center
        };

        // Turns an upward arrow towards where popups open.
        resources["PopupArrowAngle"] = Edge switch
        {
            AppBarEdge.Left => 90.0,
            AppBarEdge.Top => 180.0,
            AppBarEdge.Right => 270.0,
            _ => 0.0
        };
    }

    /// <summary>Beside the button, on the side away from the screen edge.</summary>
    public static CustomPopupPlacement[] PlacePopup(Size popup, Size button)
    {
        // Popups belong to the end of the panel, so they line up with that end.
        Point point = Edge switch
        {
            AppBarEdge.Left => new Point(button.Width + PopupGap, button.Height - popup.Height),
            AppBarEdge.Right => new Point(-popup.Width - PopupGap, button.Height - popup.Height),
            AppBarEdge.Top => new Point(button.Width - popup.Width, button.Height + PopupGap),
            _ => new Point(button.Width - popup.Width, -popup.Height - PopupGap)
        };

        return [new CustomPopupPlacement(point, IsVertical ? PopupPrimaryAxis.Vertical : PopupPrimaryAxis.Horizontal)];
    }

    /// <summary>Space the panel takes from its monitor, in the panel's own units.</summary>
    public static Thickness Reserved(AppSettings settings) => new(
        settings.PanelEdge == PanelEdge.Left ? settings.PanelHeight : 0,
        settings.PanelEdge == PanelEdge.Top ? settings.PanelHeight : 0,
        settings.PanelEdge == PanelEdge.Right ? settings.PanelHeight : 0,
        settings.PanelEdge == PanelEdge.Bottom ? settings.PanelHeight : 0);

    private static Thickness Along(double ends, double sides) =>
        IsVertical ? new Thickness(sides, ends, sides, ends) : new Thickness(ends, sides, ends, sides);

    private static void SetSize(ResourceDictionary resources, string name, double along, double across)
    {
        resources[name + "Width"] = IsVertical ? across : along;
        resources[name + "Height"] = IsVertical ? along : across;
    }
}
