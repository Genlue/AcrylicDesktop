using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.Calendar;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.Calendar;

public partial class CalendarWidget : UserControl
{
    private readonly CalendarDataSource _dataSource;

    public CalendarWidget(CalendarDataSource dataSource)
    {
        _dataSource = dataSource;
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ApplySnapshot(_dataSource.Current);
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
    }

    private void UpdateResponsiveLayout(Size size)
    {
        var mode = WidgetResponsiveHelper.Classify(size);
        CompactLayout.Visibility = mode == WidgetLayoutMode.Compact ? Visibility.Visible : Visibility.Collapsed;
        WideLayout.Visibility = mode == WidgetLayoutMode.Wide ? Visibility.Visible : Visibility.Collapsed;
        LargeLayout.Visibility = mode == WidgetLayoutMode.Large ? Visibility.Visible : Visibility.Collapsed;
        CardContainer.Padding = mode == WidgetLayoutMode.Compact ? new Thickness(8) : new Thickness(14, 10, 14, 10);
    }

    private void OnSnapshotChanged(object? sender, CalendarSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(CalendarSnapshot snapshot)
    {
        CompactHeader.Text = $"{snapshot.Month}月";
        CompactWeek.Text = snapshot.ShortWeekdayText;
        CompactDay.Text = snapshot.Day.ToString();
        CompactStats.Text = $"第{snapshot.WeekOfYear}周";

        WideMonthShort.Text = $"{snapshot.Month}月";
        WideDay.Text = snapshot.Day.ToString();
        WideWeekday.Text = snapshot.WeekdayText;
        WideYearMonth.Text = snapshot.MonthTitle;
        WideYearStats.Text = $"第 {snapshot.WeekOfYear} 周 · 第 {snapshot.DayOfYear} 天";

        LargeMonthTitle.Text = snapshot.MonthTitle;
        LargeTodayBadge.Text = $"今天 {snapshot.Day}日 · {snapshot.ShortWeekdayText}";
        RebuildMonthGrid(snapshot.MonthCells);
    }

    private void RebuildMonthGrid(IReadOnlyList<CalendarDayCell> cells)
    {
        MonthGridPanel.Children.Clear();

        var primaryBrush = Application.Current?.TryFindResource("PrimaryTextBrush") as Brush ?? Brushes.White;
        var mutedBrush = Application.Current?.TryFindResource("MutedTextBrush") as Brush ?? Brushes.Gray;
        var accentBrush = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.DeepSkyBlue;
        var accentFgBrush = Application.Current?.TryFindResource("AccentForegroundBrush") as Brush ?? Brushes.White;

        foreach (var cell in cells)
        {
            var container = new Border
            {
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(1),
                Background = cell.IsToday ? accentBrush : Brushes.Transparent
            };

            Brush fg = cell.IsToday
                ? accentFgBrush
                : (!cell.IsCurrentMonth ? mutedBrush : (cell.IsWeekend ? accentBrush : primaryBrush));

            container.Child = new TextBlock
            {
                Text = cell.DayNumber.ToString(),
                FontSize = 11.5,
                FontWeight = cell.IsToday ? FontWeights.Bold : FontWeights.Normal,
                Foreground = fg,
                Opacity = cell.IsCurrentMonth || cell.IsToday ? 1.0 : 0.62,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            MonthGridPanel.Children.Add(container);
        }
    }
}

public sealed class CalendarWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "calendar";

    public string WidgetType => TypeKey;
    public string DisplayName => "日历";
    public string Category => "时间与日期";
    public string Description => "支持迷你日卡、周次统计与完整月视图的自适应日历";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 2;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("迷你 1×1", 1, 1, 118),
        new WidgetSizePreset("日卡 2×1", 2, 1, 128),
        new WidgetSizePreset("月历 2×2", 2, 2, 240)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<CalendarDataSource>();
        return new CalendarWidget(source);
    }
}
