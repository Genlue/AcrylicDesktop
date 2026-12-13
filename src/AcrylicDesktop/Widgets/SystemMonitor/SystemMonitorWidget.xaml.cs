using System.Windows;
using System.Windows.Controls;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.Telemetry;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.SystemMonitor;

public partial class SystemMonitorWidget : UserControl
{
    private readonly SystemMonitorDataSource _dataSource;
    private SystemMonitorSnapshot _latest;

    public SystemMonitorWidget(SystemMonitorDataSource dataSource)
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
        UpdateBarWidths();
    }

    private void UpdateResponsiveLayout(Size size)
    {
        var mode = WidgetResponsiveHelper.Classify(size);
        CompactLayout.Visibility = mode == WidgetLayoutMode.Compact ? Visibility.Visible : Visibility.Collapsed;
        WideLayout.Visibility = mode == WidgetLayoutMode.Wide ? Visibility.Visible : Visibility.Collapsed;
        LargeLayout.Visibility = mode == WidgetLayoutMode.Large ? Visibility.Visible : Visibility.Collapsed;
        CardContainer.Padding = mode == WidgetLayoutMode.Compact ? new Thickness(8) : new Thickness(14, 10, 14, 10);
    }

    private void OnSnapshotChanged(object? sender, SystemMonitorSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(SystemMonitorSnapshot snapshot)
    {
        _latest = snapshot;

        CompactCpuText.Text = $"{snapshot.CpuPercent}%";
        CompactMemText.Text = $"{snapshot.MemoryPercent}%";

        WideCpuVal.Text = $"{snapshot.CpuPercent}%";
        WideMemVal.Text = $"{snapshot.MemoryPercent}%";
        WideMemLabel.Text = snapshot.MemoryTotalGb > 0 ? $"内存 {snapshot.MemoryUsedGb:0.0} / {snapshot.MemoryTotalGb:0.0} GB" : "内存";
        WideUptimeText.Text = $"开机 {snapshot.UptimeText}";
        WideStatusBadge.Text = snapshot.HasBattery
            ? $"电量 {snapshot.BatteryPercent}%{(snapshot.IsCharging ? " ⚡" : "")}"
            : "电源在线";

        LargeCpuVal.Text = $"{snapshot.CpuPercent}%";
        LargeMemVal.Text = $"{snapshot.MemoryPercent}%";
        LargeMemDetail.Text = $"{snapshot.MemoryUsedGb:0.0} / {snapshot.MemoryTotalGb:0.0} GB";
        LargeUptimeText.Text = $"已开机：{snapshot.UptimeText}";
        LargePowerBadge.Text = snapshot.HasBattery
            ? $"电池 {snapshot.BatteryPercent}%{(snapshot.IsCharging ? " (充电中)" : "")}"
            : "交流供电";

        UpdateBarWidths();
    }

    private void UpdateBarWidths()
    {
        double cpuRatio = Math.Clamp(_latest.CpuPercent / 100.0, 0.04, 1.0);
        double memRatio = Math.Clamp(_latest.MemoryPercent / 100.0, 0.04, 1.0);

        SetBarWidth(CompactCpuTrack, CompactCpuBar, cpuRatio, 90);
        SetBarWidth(CompactMemTrack, CompactMemBar, memRatio, 90);
        SetBarWidth(WideCpuTrack, WideCpuBar, cpuRatio, 100);
        SetBarWidth(WideMemTrack, WideMemBar, memRatio, 100);
        SetBarWidth(LargeCpuTrack, LargeCpuBar, cpuRatio, 200);
        SetBarWidth(LargeMemTrack, LargeMemBar, memRatio, 200);
    }

    private static void SetBarWidth(FrameworkElement track, FrameworkElement bar, double ratio, double fallbackWidth)
    {
        double w = track.ActualWidth > 0 ? track.ActualWidth : fallbackWidth;
        bar.Width = Math.Max(4, w * ratio);
    }
}

public sealed class SystemMonitorWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "system-monitor";

    public string WidgetType => TypeKey;
    public string DisplayName => "系统监控";
    public string Category => "系统工具";
    public string Description => "实时监测 CPU 占用、物理内存用量、电量与开机时长";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 1;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("紧凑 1×1", 1, 1, 118),
        new WidgetSizePreset("双栏 2×1", 2, 1, 128),
        new WidgetSizePreset("详情 2×2", 2, 2, 210)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<SystemMonitorDataSource>();
        return new SystemMonitorWidget(source);
    }
}
