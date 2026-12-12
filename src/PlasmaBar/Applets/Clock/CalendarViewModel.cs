using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PlasmaBar.Applets.Clock;

/// <summary>One cell in the calendar grid: either a week number or a day.</summary>
public sealed class CalendarCell
{
    public string Text { get; init; } = string.Empty;

    public bool IsWeekNumber { get; init; }

    public bool IsCurrentMonth { get; init; } = true;

    public bool IsToday { get; init; }

    public string ToolTip { get; init; } = string.Empty;
}

/// <summary>
/// Builds a Monday-first, ISO-week-numbered month grid for the clock popup.
/// The grid is rebuilt whenever the displayed month changes.
/// </summary>
public sealed partial class CalendarViewModel : ObservableObject
{
    private static readonly CultureInfo Culture = CultureInfo.CurrentCulture;

    private DateTime _displayMonth;

    [ObservableProperty]
    private string _monthHeader = string.Empty;

    public CalendarViewModel()
    {
        BuildDayHeaders();
        ShowMonth(DateTime.Today);
    }

    /// <summary>Week-number column followed by seven day columns.</summary>
    public ObservableCollection<string> DayHeaders { get; } = new();

    /// <summary>All cells, eight per row (week number + Monday..Sunday).</summary>
    public ObservableCollection<CalendarCell> Cells { get; } = new();

    public DateTime DisplayMonth => _displayMonth;

    public void ShowMonth(DateTime date)
    {
        _displayMonth = new DateTime(date.Year, date.Month, 1);
        MonthHeader = _displayMonth.ToString("Y", Culture);

        Cells.Clear();

        DateTime today = DateTime.Today;

        // Monday on or before the first of the month.
        int leadingDays = ((int)_displayMonth.DayOfWeek + 6) % 7;
        DateTime firstMonday = _displayMonth.AddDays(-leadingDays);

        // Sunday on or after the last of the month.
        DateTime lastOfMonth = _displayMonth.AddMonths(1).AddDays(-1);
        int trailingDays = (7 - (((int)lastOfMonth.DayOfWeek + 6) % 7) - 1) % 7;
        DateTime lastSunday = lastOfMonth.AddDays(trailingDays);

        for (DateTime weekStart = firstMonday; weekStart <= lastSunday; weekStart = weekStart.AddDays(7))
        {
            Cells.Add(new CalendarCell
            {
                Text = ISOWeek.GetWeekOfYear(weekStart).ToString(Culture),
                IsWeekNumber = true,
                ToolTip = "Week " + ISOWeek.GetWeekOfYear(weekStart).ToString(Culture)
            });

            for (int day = 0; day < 7; day++)
            {
                DateTime dateOfCell = weekStart.AddDays(day);

                Cells.Add(new CalendarCell
                {
                    Text = dateOfCell.Day.ToString(Culture),
                    IsCurrentMonth =
                        dateOfCell.Month == _displayMonth.Month &&
                        dateOfCell.Year == _displayMonth.Year,
                    IsToday = dateOfCell.Date == today,
                    ToolTip = dateOfCell.ToString("D", Culture)
                });
            }
        }
    }

    [RelayCommand]
    private void PreviousMonth()
    {
        ShowMonth(_displayMonth.AddMonths(-1));
    }

    [RelayCommand]
    private void NextMonth()
    {
        ShowMonth(_displayMonth.AddMonths(1));
    }

    [RelayCommand]
    private void ShowToday()
    {
        ShowMonth(DateTime.Today);
    }

    private void BuildDayHeaders()
    {
        DayHeaders.Clear();
        DayHeaders.Add(string.Empty);

        string[] abbreviated = Culture.DateTimeFormat.AbbreviatedDayNames;

        for (int i = 0; i < 7; i++)
        {
            DayHeaders.Add(abbreviated[((int)DayOfWeek.Monday + i) % 7]);
        }
    }
}
