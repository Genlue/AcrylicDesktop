using System.Globalization;
using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Calendar;

public sealed record CalendarDayCell(
    int DayNumber,
    bool IsCurrentMonth,
    bool IsToday,
    bool IsWeekend);

public sealed record CalendarSnapshot(
    int Year,
    int Month,
    int Day,
    string MonthTitle,
    string WeekdayText,
    string ShortWeekdayText,
    int WeekOfYear,
    int DayOfYear,
    IReadOnlyList<CalendarDayCell> MonthCells);

/// <summary>
/// Background calendar data source generating today's date details and a Monday-first 6x7 month grid.
/// </summary>
public sealed class CalendarDataSource : ObservableDataSource<CalendarSnapshot>
{
    private static readonly string[] WeekdaysFull = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];
    private static readonly string[] WeekdaysShort = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];

    private Timer? _timer;

    public override string SourceId => "calendar";

    public CalendarDataSource() : base(CaptureNow())
    {
    }

    public override void Start()
    {
        if (_timer != null) return;
        Publish(CaptureNow());
        _timer = new Timer(_ => Publish(CaptureNow()), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public override void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public override void RefreshNow() => Publish(CaptureNow());

    internal static CalendarSnapshot CaptureNow(DateTime? nowOverride = null)
    {
        var today = (nowOverride ?? DateTime.Now).Date;
        var firstOfMonth = new DateTime(today.Year, today.Month, 1);

        // Monday = 0 .. Sunday = 6
        int offset = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        var gridStart = firstOfMonth.AddDays(-offset);

        var cells = new List<CalendarDayCell>(42);
        for (int i = 0; i < 42; i++)
        {
            var d = gridStart.AddDays(i);
            bool isWeekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            cells.Add(new CalendarDayCell(
                DayNumber: d.Day,
                IsCurrentMonth: d.Month == today.Month,
                IsToday: d == today,
                IsWeekend: isWeekend));
        }

        int weekOfYear = CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(
            today,
            CalendarWeekRule.FirstFourDayWeek,
            DayOfWeek.Monday);

        return new CalendarSnapshot(
            Year: today.Year,
            Month: today.Month,
            Day: today.Day,
            MonthTitle: $"{today.Year}年{today.Month}月",
            WeekdayText: WeekdaysFull[(int)today.DayOfWeek],
            ShortWeekdayText: WeekdaysShort[(int)today.DayOfWeek],
            WeekOfYear: weekOfYear,
            DayOfYear: today.DayOfYear,
            MonthCells: cells);
    }
}
