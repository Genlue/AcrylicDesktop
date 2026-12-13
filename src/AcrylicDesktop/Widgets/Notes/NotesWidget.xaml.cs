using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.Notes;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.Notes;

public partial class NotesWidget : UserControl
{
    private readonly NotesDataSource _dataSource;

    public NotesWidget(NotesDataSource dataSource)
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
        FullLayout.Visibility = mode == WidgetLayoutMode.Compact ? Visibility.Collapsed : Visibility.Visible;
        CardContainer.Padding = mode == WidgetLayoutMode.Compact ? new Thickness(8) : new Thickness(14, 10, 14, 10);
    }

    private void OnSnapshotChanged(object? sender, NotesSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(NotesSnapshot snapshot)
    {
        int pending = snapshot.Items.Count(n => !n.IsDone);
        int done = snapshot.Items.Count - pending;

        CompactCountText.Text = pending.ToString();
        CompactPreviewText.Text = snapshot.Items.FirstOrDefault(n => !n.IsDone)?.Text ?? "暂无待办";
        PendingBadgeText.Text = pending.ToString();
        ClearDoneBtn.Visibility = done > 0 ? Visibility.Visible : Visibility.Collapsed;

        NotesListPanel.Children.Clear();
        var primaryBrush = Application.Current?.TryFindResource("PrimaryTextBrush") as Brush ?? Brushes.White;
        var secondaryBrush = Application.Current?.TryFindResource("SecondaryTextBrush") as Brush ?? Brushes.White;
        var mutedBrush = Application.Current?.TryFindResource("MutedTextBrush") as Brush ?? Brushes.Gray;
        var accentBrush = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.DeepSkyBlue;
        var btnStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        if (snapshot.Items.Count == 0)
        {
            NotesListPanel.Children.Add(new TextBlock
            {
                Text = "暂无便签，点击右上角 + 添加。",
                FontSize = 11.5,
                Foreground = secondaryBrush,
                Margin = new Thickness(0, 8, 0, 0)
            });
            return;
        }

        foreach (var item in snapshot.Items)
        {
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 2, 0, 2) };
            string capturedId = item.Id;

            var delBtn = new Button
            {
                Content = "✕",
                Width = 18,
                Height = 18,
                Padding = new Thickness(0),
                FontSize = 9.5,
                Margin = new Thickness(6, 0, 0, 0),
                Opacity = 0.85,
                Style = btnStyle,
                VerticalAlignment = VerticalAlignment.Center
            };
            delBtn.Click += (_, _) => _dataSource.RemoveNote(capturedId);
            DockPanel.SetDock(delBtn, Dock.Right);
            row.Children.Add(delBtn);

            var toggleBtn = new Button
            {
                Content = item.IsDone ? "✓" : "○",
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11,
                Foreground = item.IsDone ? accentBrush : secondaryBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggleBtn.Click += (_, _) => _dataSource.ToggleDone(capturedId);
            DockPanel.SetDock(toggleBtn, Dock.Left);
            row.Children.Add(toggleBtn);

            var text = new TextBlock
            {
                Text = item.Text,
                FontSize = 12,
                Foreground = item.IsDone ? mutedBrush : primaryBrush,
                TextDecorations = item.IsDone ? TextDecorations.Strikethrough : null,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(text);

            NotesListPanel.Children.Add(row);
        }
    }

    private void OnAddNoteClick(object sender, RoutedEventArgs e)
    {
        var dlg = new QuickInputDialog("新建便签", "输入待办或备忘内容");
        dlg.ShowDialog();
        if (dlg.Accepted && !string.IsNullOrWhiteSpace(dlg.PrimaryValue))
        {
            _dataSource.AddNote(dlg.PrimaryValue);
        }
    }

    private void OnClearDoneClick(object sender, RoutedEventArgs e)
    {
        _dataSource.ClearCompleted();
    }
}

public sealed class NotesWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "notes";

    public string WidgetType => TypeKey;
    public string DisplayName => "快捷便签";
    public string Category => "效率与生活";
    public string Description => "桌面与侧边栏同步的轻量待办清单，支持勾选与一键清理";
    public bool SupportsCustomCity => false;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 2;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("紧凑 1×1", 1, 1, 118),
        new WidgetSizePreset("标准 2×1", 2, 1, 134),
        new WidgetSizePreset("清单 2×2", 2, 2, 200)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<NotesDataSource>();
        return new NotesWidget(source);
    }
}
