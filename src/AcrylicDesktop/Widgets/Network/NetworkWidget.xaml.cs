using System.Windows;
using System.Windows.Controls;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.Network;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.Network;

public partial class NetworkWidget : UserControl
{
    private readonly NetworkDataSource _dataSource;

    public NetworkWidget(NetworkDataSource dataSource)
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

    private void OnSnapshotChanged(object? sender, NetworkSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(NetworkSnapshot snapshot)
    {
        CompactDownText.Text = snapshot.DownloadText;
        CompactUpText.Text = snapshot.UploadText;

        WideIpText.Text = snapshot.IsConnected ? snapshot.LocalIp : "未连接";
        WideDownText.Text = snapshot.DownloadText;
        WideUpText.Text = snapshot.UploadText;
        WideNicText.Text = snapshot.IsConnected ? $"接口：{snapshot.InterfaceName}" : "等待网络连接";

        LargeStatusBadge.Text = snapshot.IsConnected ? "已连接" : "离线";
        LargeDownText.Text = snapshot.DownloadText;
        LargeUpText.Text = snapshot.UploadText;
        LargeNicText.Text = snapshot.InterfaceName;
        LargeIpText.Text = snapshot.LocalIp;
    }
}

public sealed class NetworkWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "network";

    public string WidgetType => TypeKey;
    public string DisplayName => "实时网速";
    public string Category => "系统工具";
    public string Description => "实时监控上传/下载速率、当前网络接口与局域网 IP";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 1;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("紧凑 1×1", 1, 1, 118),
        new WidgetSizePreset("标准 2×1", 2, 1, 120),
        new WidgetSizePreset("详情 2×2", 2, 2, 190)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<NetworkDataSource>();
        return new NetworkWidget(source);
    }
}
