using System.Windows;
using System.Windows.Controls;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.Clock;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.Clock;

public partial class ClockWidget : UserControl
{
    private readonly ClockDataSource _dataSource;
    private ClockSnapshot _latest;

    public ClockWidget(ClockDataSource dataSource)
    {
        _dataSource = dataSource;
        _latest = _dataSource.Current;
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ApplySnapshot(_latest);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _dataSource.SnapshotChanged += OnSnapshotChanged;
        ApplySnapshot(_dataSource.Current);
        UpdateResponsiveLayout(new Size(ActualWidth, ActualHeight));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _dataSource.SnapshotChanged -= OnSnapshotChanged;
    }

    private void OnWidgetSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize);
        UpdateProgressWidths();
    }

    private void UpdateResponsiveLayout(Size size)
    {
        var mode = WidgetResponsiveHelper.Classify(size);
        CompactLayout.Visibility = mode == WidgetLayoutMode.Compact ? Visibility.Visible : Visibility.Collapsed;
        WideLayout.Visibility = mode == WidgetLayoutMode.Wide ? Visibility.Visible : Visibility.Collapsed;
        LargeLayout.Visibility = mode == WidgetLayoutMode.Large ? Visibility.Visible : Visibility.Collapsed;
        CardContainer.Padding = mode == WidgetLayoutMode.Compact ? new Thickness(8) : new Thickness(14, 10, 14, 10);
    }

    private void OnSnapshotChanged(object? sender, ClockSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(ClockSnapshot snapshot)
    {
        _latest = snapshot;
        int pct = (int)Math.Round(snapshot.DayProgress * 100);

        // Compact
        CompactDateShort.Text = DateTime.Now.ToString("MM/dd");
        CompactPeriod.Text = snapshot.PeriodText;
        CompactTime.Text = snapshot.TimeMain;
        CompactSub.Text = snapshot.WeekdayText;

        // Wide
        WideDate.Text = $"{snapshot.WeekdayText} · {DateTime.Now:M月d日}";
        WideWeekday.Text = $"{snapshot.PeriodText} · {pct}%";
        WideTimeMain.Text = snapshot.TimeMain;
        WideSeconds.Text = snapshot.Seconds;

        // Large
        LargePeriod.Text = $"{snapshot.WeekdayText.Replace("星期", "周")} · {snapshot.PeriodText}";
        LargeWeekday.Text = snapshot.WeekdayText;
        LargeTimeMain.Text = snapshot.TimeMain;
        LargeSeconds.Text = snapshot.Seconds;
        LargeDate.Text = snapshot.DateText;
        LargeProgressText.Text = $"{pct}%";

        UpdateProgressWidths();
    }

    private void UpdateProgressWidths()
    {
        double compactTrack = CompactProgressTrack.ActualWidth > 0 ? CompactProgressTrack.ActualWidth : Math.Max(40, ActualWidth - 18);
        CompactProgressBar.Width = Math.Max(4, compactTrack * _latest.DayProgress);

        double wideTrack = WideProgressTrack.ActualWidth > 0 ? WideProgressTrack.ActualWidth : Math.Max(40, ActualWidth - 28);
        WideProgressBar.Width = Math.Max(4, wideTrack * _latest.DayProgress);

        double largeTrack = LargeProgressTrack.ActualWidth > 0 ? LargeProgressTrack.ActualWidth : Math.Max(60, ActualWidth - 28);
        LargeProgressFill.Width = Math.Max(6, largeTrack * _latest.DayProgress);
    }
}

public sealed class ClockWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "clock";

    public string WidgetType => TypeKey;
    public string DisplayName => "时钟";
    public string Category => "时间与日期";
    public string Description => "自适应多尺寸的数字时钟，含日期、星期与今日进度";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 1;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("紧凑 1×1", 1, 1, 118),
        new WidgetSizePreset("标准 2×1", 2, 1, 128),
        new WidgetSizePreset("大图 2×2", 2, 2, 168),
        new WidgetSizePreset("宽屏 3×1", 3, 1, 128)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<ClockDataSource>();
        return new ClockWidget(source);
    }
}
