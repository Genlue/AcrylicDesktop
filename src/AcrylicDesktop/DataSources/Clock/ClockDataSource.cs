using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Clock;

public sealed record ClockSnapshot(
    string HourText,
    string MinuteText,
    string TimeMain,
    string Seconds,
    string DateText,
    string WeekdayText,
    string PeriodText,
    double DayProgress);

/// <summary>
/// Background clock data source emitting current time, date, weekday, period, and day progress without UI dependencies.
/// </summary>
public sealed class ClockDataSource : ObservableDataSource<ClockSnapshot>
{
    private static readonly string[] ChineseWeekdays =
    [
        "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"
    ];

    private Timer? _timer;

    public override string SourceId => "clock";

    public ClockDataSource() : base(CaptureNow())
    {
    }

    public override void Start()
    {
        if (_timer != null) return;
        Publish(CaptureNow());
        int dueMs = Math.Max(50, 1000 - DateTime.Now.Millisecond);
        _timer = new Timer(_ => Publish(CaptureNow()), null, dueMs, 1000);
    }

    public override void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public override void RefreshNow() => Publish(CaptureNow());

    internal static ClockSnapshot CaptureNow(DateTime? nowOverride = null)
    {
        var now = nowOverride ?? DateTime.Now;
        string period = now.Hour switch
        {
            < 5 => "凌晨",
            < 8 => "清晨",
            < 12 => "上午",
            < 14 => "中午",
            < 18 => "下午",
            < 20 => "傍晚",
            _ => "晚上"
        };

        double dayProgress = Math.Clamp(now.TimeOfDay.TotalSeconds / 86400.0, 0.0, 1.0);

        return new ClockSnapshot(
            HourText: now.ToString("HH"),
            MinuteText: now.ToString("mm"),
            TimeMain: now.ToString("HH:mm"),
            Seconds: now.ToString("ss"),
            DateText: now.ToString("yyyy年M月d日"),
            WeekdayText: ChineseWeekdays[(int)now.DayOfWeek],
            PeriodText: period,
            DayProgress: dayProgress);
    }
}
