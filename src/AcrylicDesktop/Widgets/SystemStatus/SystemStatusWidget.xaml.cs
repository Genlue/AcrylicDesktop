using System.Windows;
using System.Windows.Controls;
using AcrylicDesktop.DataSources.Status;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.SystemStatus;

public partial class SystemStatusWidget : UserControl
{
    private readonly string _monitorStableId;
    private readonly DesktopStatusDataSource _dataSource;

    public SystemStatusWidget(string monitorStableId, DesktopStatusDataSource dataSource)
    {
        _monitorStableId = monitorStableId;
        _dataSource = dataSource;

        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        ApplySnapshot(_dataSource.GetForMonitor(_monitorStableId));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _dataSource.SnapshotChanged += OnSnapshotChanged;
        ApplySnapshot(_dataSource.GetForMonitor(_monitorStableId));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _dataSource.SnapshotChanged -= OnSnapshotChanged;
    }

    private void OnSnapshotChanged(object? sender, IReadOnlyDictionary<string, DesktopStatusSnapshot> snapshots)
    {
        if (snapshots.TryGetValue(_monitorStableId, out var snapshot))
        {
            Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
        }
    }

    private void ApplySnapshot(DesktopStatusSnapshot? snapshot)
    {
        if (snapshot == null) return;

        StatusBadgeText.Text = snapshot.IsLocked ? "桌面常驻 · 已锁定" : "桌面常驻 · 编辑中";
        MonitorBadgeText.Text = snapshot.IsPrimary ? "主屏幕" : "副屏幕";
        DisplayInfoText.Text = $"{snapshot.MonitorFriendlyName} · {snapshot.WidthPx}×{snapshot.HeightPx} ({snapshot.ScalePercent}%)";
        ThemeInfoText.Text = $"主题：{snapshot.ThemeLabel} · 防 Win+D 常驻已开启";
    }
}

public sealed class SystemStatusWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "system-status";

    public string WidgetType => TypeKey;
    public string DisplayName => "屏幕与状态";
    public string Category => "系统工具";
    public string Description => "显示当前屏幕分辨率、DPI 缩放与主题常驻状态";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 1;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("标准 2×1", 2, 1, 128),
        new WidgetSizePreset("大卡片 3×2", 3, 2, 150)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<DesktopStatusDataSource>();
        return new SystemStatusWidget(context.MonitorStableId, source);
    }
}
