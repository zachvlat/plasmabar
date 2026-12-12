using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PlasmaBar.Panel;

namespace PlasmaBar.Applets.Clock;

public partial class ClockApplet : UserControl
{
    private readonly Action _closeCalendar;

    public ClockApplet()
    {
        _closeCalendar = CloseCalendar;
        InitializeComponent();
    }

    private PanelViewModel? Panel => DataContext as PanelViewModel;

    private void OnClockClick(object sender, RoutedEventArgs e)
    {
        FileLogger.Debug($"Clock click: IsOpen={CalendarPopup.IsOpen}.");
        if (CalendarPopup.IsOpen)
        {
            CalendarPopup.IsOpen = false;
            return;
        }

        Panel?.Calendar.ShowMonth(DateTime.Today);
        CalendarPopup.IsOpen = true;
    }

    private void OnCalendarPopupOpened(object sender, EventArgs e)
    {
        FileLogger.Debug("Calendar: popup opened.");
        PopupCoordinator.Instance.Opened(
            _closeCalendar,
            () => PopupCoordinator.GetPopupBounds(CalendarPopup),
            () => PopupCoordinator.GetElementBounds(ClockButton));
    }

    private void OnCalendarPopupClosed(object sender, EventArgs e)
    {
        FileLogger.Debug($"Calendar: popup closed (IsOpen={CalendarPopup.IsOpen}).");

        // A toggle followed by a quick reopen can deliver this event late.
        if (CalendarPopup.IsOpen)
        {
            return;
        }

        PopupCoordinator.Instance.Closed(_closeCalendar);
    }

    private void CloseCalendar()
    {
        if (CalendarPopup.IsOpen)
        {
            CalendarPopup.IsOpen = false;
        }
    }

    /// <summary>
    /// Align the calendar to the right edge of the clock and open above it.
    /// Must be public: the XAML type converter binds delegate-valued properties
    /// through <c>Delegate.CreateDelegate</c>, which only sees public methods.
    /// </summary>
    public CustomPopupPlacement[] OnCalendarPlacement(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        return new[]
        {
            new CustomPopupPlacement(
                new Point(targetSize.Width - popupSize.Width, -popupSize.Height - 6),
                PopupPrimaryAxis.Horizontal)
        };
    }
}
