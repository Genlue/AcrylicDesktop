using System.Windows;
using System.Windows.Controls;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.Countdown;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.Countdown;

public partial class CountdownWidget : UserControl
{
    private readonly CountdownDataSource _dataSource;
    private CountdownSnapshot _latest;

    public CountdownWidget(CountdownDataSource dataSource)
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
    }

    private void UpdateResponsiveLayout(Size size)
    {
        var mode = WidgetResponsiveHelper.Classify(size);
        CompactLayout.Visibility = mode == WidgetLayoutMode.Compact ? Visibility.Visible : Visibility.Collapsed;
        WideLayout.Visibility = mode == WidgetLayoutMode.Wide ? Visibility.Visible : Visibility.Collapsed;
        LargeLayout.Visibility = mode == WidgetLayoutMode.Large ? Visibility.Visible : Visibility.Collapsed;
        CardContainer.Padding = mode == WidgetLayoutMode.Compact ? new Thickness(8) : new Thickness(14, 10, 14, 10);
    }

    private void OnSnapshotChanged(object? sender, CountdownSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(CountdownSnapshot snapshot)
    {
        _latest = snapshot;
        string prefix = snapshot.IsPast ? "已过" : "还有";
        string daysStr = snapshot.DaysRemaining.ToString();

        CompactTitle.Text = snapshot.Title;
        CompactDays.Text = daysStr;
        CompactDate.Text = snapshot.TargetDate.ToString("MM/dd");

        WidePrefix.Text = snapshot.IsPast ? "已过" : "距离";
        WideTitle.Text = snapshot.Title;
        WideDate.Text = snapshot.TargetDate.ToString("yyyy年M月d日");
        WideDays.Text = daysStr;

        LargeHeader.Text = $"{prefix}天数";
        LargeTitle.Text = snapshot.Title;
        LargeDays.Text = daysStr;
        LargeDate.Text = $"目标日期：{snapshot.TargetDate:yyyy-MM-dd}";
    }

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        var dlg = new QuickInputDialog(
            "编辑倒数日",
            "事件名称（如：春节、考试、项目上线）",
            _latest.Title,
            showDateInput: true,
            initialDate: _latest.TargetDate);
        dlg.ShowDialog();
        if (dlg.Accepted && dlg.ParsedDate is { } dt)
        {
            _dataSource.UpdateTarget(dlg.PrimaryValue, dt);
        }
    }
}

public sealed class CountdownWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "countdown";

    public string WidgetType => TypeKey;
    public string DisplayName => "倒数日";
    public string Category => "时间与日期";
    public string Description => "自定义重要日程与纪念日倒计时，桌面与侧边栏同步";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 1;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("紧凑 1×1", 1, 1, 118),
        new WidgetSizePreset("标准 2×1", 2, 1, 120),
        new WidgetSizePreset("大图 2×2", 2, 2, 180)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<CountdownDataSource>();
        return new CountdownWidget(source);
    }
}
