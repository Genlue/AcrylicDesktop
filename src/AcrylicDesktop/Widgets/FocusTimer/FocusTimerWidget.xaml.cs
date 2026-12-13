using System.Windows;
using System.Windows.Controls;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.FocusTimer;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.FocusTimer;

public partial class FocusTimerWidget : UserControl
{
    private readonly FocusTimerDataSource _dataSource;
    private FocusTimerSnapshot _latest;

    public FocusTimerWidget(FocusTimerDataSource dataSource)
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
        UpdateProgressBars();
    }

    private void UpdateResponsiveLayout(Size size)
    {
        var mode = WidgetResponsiveHelper.Classify(size);
        CompactLayout.Visibility = mode == WidgetLayoutMode.Compact ? Visibility.Visible : Visibility.Collapsed;
        WideLayout.Visibility = mode == WidgetLayoutMode.Wide ? Visibility.Visible : Visibility.Collapsed;
        LargeLayout.Visibility = mode == WidgetLayoutMode.Large ? Visibility.Visible : Visibility.Collapsed;
        CardContainer.Padding = mode == WidgetLayoutMode.Compact ? new Thickness(8) : new Thickness(14, 10, 14, 10);
    }

    private void OnSnapshotChanged(object? sender, FocusTimerSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(FocusTimerSnapshot snapshot)
    {
        _latest = snapshot;
        string modeLabel = snapshot.IsBreak ? "休息时间" : "番茄专注";
        string playLabel = snapshot.IsRunning ? "⏸ 暂停" : "▶ 开始";

        CompactModeText.Text = snapshot.IsBreak ? "休息" : "专注";
        CompactTimeText.Text = snapshot.FormattedTime;
        CompactPlayBtn.Content = playLabel;

        WideModeText.Text = modeLabel;
        WideSessionsText.Text = $" · 已完成 {snapshot.CompletedSessions} 轮";
        WideTimeText.Text = snapshot.FormattedTime;
        WidePlayBtn.Content = playLabel;

        LargeModeText.Text = modeLabel;
        LargeSessionsText.Text = $"已完成 {snapshot.CompletedSessions} 轮";
        LargeTimeText.Text = snapshot.FormattedTime;
        LargePlayBtn.Content = snapshot.IsRunning ? "⏸ 暂停" : (snapshot.IsBreak ? "▶ 开始休息" : "▶ 开始专注");

        UpdateProgressBars();
    }

    private void UpdateProgressBars()
    {
        double wTrack = WideProgressTrack.ActualWidth > 0 ? WideProgressTrack.ActualWidth : Math.Max(40, ActualWidth - 28);
        WideProgressBar.Width = Math.Max(4, wTrack * _latest.Progress);

        double lTrack = LargeProgressTrack.ActualWidth > 0 ? LargeProgressTrack.ActualWidth : Math.Max(60, ActualWidth - 28);
        LargeProgressBar.Width = Math.Max(4, lTrack * _latest.Progress);
    }

    private void OnTogglePlayClick(object sender, RoutedEventArgs e) => _dataSource.ToggleStartPause();
    private void OnResetClick(object sender, RoutedEventArgs e) => _dataSource.Reset();
    private void OnPreset15Click(object sender, RoutedEventArgs e) => _dataSource.SetFocusMinutes(15);
    private void OnPreset25Click(object sender, RoutedEventArgs e) => _dataSource.SetFocusMinutes(25);
    private void OnPreset45Click(object sender, RoutedEventArgs e) => _dataSource.SetFocusMinutes(45);
    private void OnBreakClick(object sender, RoutedEventArgs e) => _dataSource.SwitchMode(true);
}

public sealed class FocusTimerWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "focus-timer";

    public string WidgetType => TypeKey;
    public string DisplayName => "番茄专注";
    public string Category => "效率与生活";
    public string Description => "桌面与侧边栏同步的专注倒计时，支持快捷预设与轮次统计";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 1;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("紧凑 1×1", 1, 1, 118),
        new WidgetSizePreset("标准 2×1", 2, 1, 126),
        new WidgetSizePreset("完整 2×2", 2, 2, 200)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<FocusTimerDataSource>();
        return new FocusTimerWidget(source);
    }
}
