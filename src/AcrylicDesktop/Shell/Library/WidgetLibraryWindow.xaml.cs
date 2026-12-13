using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Desktop;
using AcrylicDesktop.Shell.Native;
using AcrylicDesktop.Shell.Sidebar;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Shell.Library;

public enum LibraryTargetKind
{
    Desktop,
    Sidebar
}

public partial class WidgetLibraryWindow : Window
{
    private readonly ThemeService _themeService;
    private readonly MonitorService _monitorService;
    private readonly WidgetRegistry _widgetRegistry;
    private readonly WidgetDataProvider _dataProvider;
    private readonly DesktopWindowManager _desktopManager;
    private readonly SidebarWindow _sidebarWindow;
    private readonly DispatcherTimer _toastTimer;

    private LibraryTargetKind _targetKind;
    private string _selectedMonitorId;
    private string _selectedCategory = "全部";
    private readonly Dictionary<string, int> _selectedPresetIndex = new(StringComparer.OrdinalIgnoreCase);

    public WidgetLibraryWindow(
        ThemeService themeService,
        MonitorService monitorService,
        WidgetRegistry widgetRegistry,
        WidgetDataProvider dataProvider,
        DesktopWindowManager desktopManager,
        SidebarWindow sidebarWindow,
        LibraryTargetKind initialTarget = LibraryTargetKind.Desktop,
        string? initialMonitorId = null)
    {
        _themeService = themeService;
        _monitorService = monitorService;
        _widgetRegistry = widgetRegistry;
        _dataProvider = dataProvider;
        _desktopManager = desktopManager;
        _sidebarWindow = sidebarWindow;
        _targetKind = initialTarget;

        _selectedMonitorId = initialMonitorId
            ?? (_monitorService.Monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitorService.Monitors.FirstOrDefault())?.StableId
            ?? string.Empty;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastText.Text = string.Empty;
        };

        InitializeComponent();
        UpdateTargetButtons();
        RebuildMonitorPills();
        RebuildCategories();
        RebuildGallery();

        _themeService.ThemeChanged += OnThemeChanged;
        _monitorService.MonitorsChanged += OnMonitorsChanged;
    }

    public void ConfigureTarget(LibraryTargetKind target, string? monitorId = null)
    {
        _targetKind = target;
        if (!string.IsNullOrWhiteSpace(monitorId))
        {
            _selectedMonitorId = monitorId;
        }
        UpdateTargetButtons();
        RebuildMonitorPills();
        RebuildGallery();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyAcrylic();
    }

    protected override void OnClosed(EventArgs e)
    {
        _toastTimer.Stop();
        _themeService.ThemeChanged -= OnThemeChanged;
        _monitorService.MonitorsChanged -= OnMonitorsChanged;
        base.OnClosed(e);
    }

    private void OnThemeChanged(object? sender, bool isDark)
    {
        ApplyAcrylic();
        UpdateTargetButtons();
        RebuildMonitorPills();
        RebuildCategories();
        RebuildGallery();
    }

    private void OnMonitorsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_monitorService.Monitors.Any(m => string.Equals(m.StableId, _selectedMonitorId, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedMonitorId = (_monitorService.Monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitorService.Monitors.FirstOrDefault())?.StableId ?? string.Empty;
            }
            RebuildMonitorPills();
        });
    }

    private void ApplyAcrylic()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        NativeDesktopHelper.ApplyAcrylicEffect(
            this,
            _themeService.IsDarkMode,
            _themeService.GetAcrylicTintColor(),
            Win32Interop.DWMWCP_ROUND);
    }

    private void UpdateTargetButtons()
    {
        var accentStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        TargetDesktopBtn.Style = _targetKind == LibraryTargetKind.Desktop ? accentStyle : normalStyle;
        TargetSidebarBtn.Style = _targetKind == LibraryTargetKind.Sidebar ? accentStyle : normalStyle;
        MonitorTargetPanel.Visibility = _targetKind == LibraryTargetKind.Desktop ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RebuildMonitorPills()
    {
        MonitorTargetPanel.Children.Clear();
        if (_monitorService.Monitors.Count <= 1) return;

        var accentStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        int idx = 1;
        foreach (var mon in _monitorService.Monitors)
        {
            string label = mon.IsPrimary ? "主屏" : $"副屏{idx}";
            bool selected = string.Equals(mon.StableId, _selectedMonitorId, StringComparison.OrdinalIgnoreCase);

            var btn = new Button
            {
                Content = label,
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12,
                Margin = new Thickness(0, 0, 6, 0),
                Style = selected ? accentStyle : normalStyle
            };
            string captured = mon.StableId;
            btn.Click += (_, _) =>
            {
                _selectedMonitorId = captured;
                RebuildMonitorPills();
            };
            MonitorTargetPanel.Children.Add(btn);
            idx++;
        }
    }

    private void RebuildCategories()
    {
        CategoryPanel.Children.Clear();
        var accentStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        var categories = new List<string> { "全部" };
        categories.AddRange(_widgetRegistry.GetCategories());

        foreach (string cat in categories)
        {
            bool selected = string.Equals(cat, _selectedCategory, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Content = cat,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 6),
                Style = selected ? accentStyle : normalStyle
            };
            string capturedCat = cat;
            btn.Click += (_, _) =>
            {
                _selectedCategory = capturedCat;
                RebuildCategories();
                RebuildGallery();
            };
            CategoryPanel.Children.Add(btn);
        }
    }

    private void RebuildGallery()
    {
        GalleryPanel.Children.Clear();
        var items = _widgetRegistry.Query(SearchTextBox.Text, _selectedCategory);

        var primaryBrush = Application.Current?.TryFindResource("PrimaryTextBrush") as Brush;
        var secondaryBrush = Application.Current?.TryFindResource("SecondaryTextBrush") as Brush;
        var badgeBrush = Application.Current?.TryFindResource("BadgeBackgroundBrush") as Brush;
        var borderBrush = Application.Current?.TryFindResource("CardBorderBrush") as Brush;
        var badgeStyle = Application.Current?.TryFindResource("FluentBadgeStyle") as Style;
        var accentBtnStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalBtnStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        string previewMonitorId = string.IsNullOrEmpty(_selectedMonitorId)
            ? (_monitorService.Monitors.FirstOrDefault()?.StableId ?? "preview")
            : _selectedMonitorId;

        if (items.Count == 0)
        {
            GalleryPanel.Children.Add(new TextBlock
            {
                Text = "没有找到匹配的小组件。",
                FontSize = 13,
                Foreground = secondaryBrush,
                Margin = new Thickness(8, 16, 0, 0)
            });
            return;
        }

        foreach (var def in items)
        {
            if (!_selectedPresetIndex.TryGetValue(def.WidgetType, out int presetIdx) || presetIdx >= def.SizePresets.Count)
            {
                presetIdx = 0;
                _selectedPresetIndex[def.WidgetType] = 0;
            }

            var outerCard = new Border
            {
                Width = 288,
                Margin = new Thickness(0, 0, 12, 12),
                Background = badgeBrush,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12)
            };

            var stack = new StackPanel();

            // Live miniature widget preview matching the selected size preset's responsive layout
            var activePreset = def.SizePresets.Count > 0
                ? def.SizePresets[Math.Clamp(presetIdx, 0, def.SizePresets.Count - 1)]
                : new WidgetSizePreset("默认", def.DefaultColumnSpan, def.DefaultRowSpan);

            var previewView = def.CreateView(new WidgetContext(previewMonitorId, $"lib-preview-{def.WidgetType}", null, _dataProvider));
            previewView.IsHitTestVisible = false;

            if (activePreset.ColumnSpan == 1 && activePreset.RowSpan == 1)
            {
                previewView.Width = 132;
                previewView.Height = 132;
            }
            else if (activePreset.RowSpan >= 2)
            {
                previewView.Width = 264;
                previewView.Height = 228;
            }
            else
            {
                previewView.Width = activePreset.ColumnSpan >= 3 ? 330 : 264;
                previewView.Height = 128;
            }

            var previewStage = new Viewbox
            {
                Height = 128,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = previewView
            };
            stack.Children.Add(previewStage);

            // Title + Category badge
            var headerRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 10, 0, 4) };
            var titleBlock = new TextBlock
            {
                Text = def.DisplayName,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = primaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(titleBlock, Dock.Left);
            headerRow.Children.Add(titleBlock);

            var catBadge = new Border { Style = badgeStyle, Padding = new Thickness(7, 2, 7, 2) };
            catBadge.Child = new TextBlock { Text = def.Category, FontSize = 10.5, Foreground = secondaryBrush };
            DockPanel.SetDock(catBadge, Dock.Right);
            headerRow.Children.Add(catBadge);
            stack.Children.Add(headerRow);

            // Description
            stack.Children.Add(new TextBlock
            {
                Text = def.Description,
                FontSize = 11.5,
                Foreground = secondaryBrush,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 32,
                Margin = new Thickness(0, 0, 0, 8)
            });

            // Size presets + Add action row
            var presetsWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            for (int i = 0; i < def.SizePresets.Count; i++)
            {
                var preset = def.SizePresets[i];
                int capturedIdx = i;
                string capturedType = def.WidgetType;
                var presetBtn = new Button
                {
                    Content = preset.Label,
                    Padding = new Thickness(8, 3, 8, 3),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 6, 4),
                    Style = i == presetIdx ? accentBtnStyle : normalBtnStyle
                };
                presetBtn.Click += (_, _) =>
                {
                    _selectedPresetIndex[capturedType] = capturedIdx;
                    RebuildGallery();
                };
                presetsWrap.Children.Add(presetBtn);
            }
            stack.Children.Add(presetsWrap);

            string addLabel = _targetKind == LibraryTargetKind.Desktop ? "+ 添加到桌面" : "+ 添加到侧边栏";
            var addBtn = new Button
            {
                Content = addLabel,
                Style = accentBtnStyle,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var capturedDef = def;
            addBtn.Click += (_, _) => AddWidgetInstance(capturedDef);
            stack.Children.Add(addBtn);

            outerCard.Child = stack;
            GalleryPanel.Children.Add(outerCard);
        }
    }

    private void AddWidgetInstance(IWidgetDefinition def)
    {
        int idx = _selectedPresetIndex.TryGetValue(def.WidgetType, out int v) ? v : 0;
        var preset = def.SizePresets.Count > 0
            ? def.SizePresets[Math.Clamp(idx, 0, def.SizePresets.Count - 1)]
            : new WidgetSizePreset("默认", def.DefaultColumnSpan, def.DefaultRowSpan);

        if (_targetKind == LibraryTargetKind.Desktop)
        {
            _desktopManager.AddWidget(_selectedMonitorId, def.WidgetType, preset.ColumnSpan, preset.RowSpan);
            ShowToast($"已添加「{def.DisplayName}」到桌面");
        }
        else
        {
            _sidebarWindow.AddWidgetInstance(def.WidgetType, preset.ColumnSpan, preset.RowSpan);
            ShowToast($"已添加「{def.DisplayName}」到侧边组件栏");
        }
    }

    private void ShowToast(string message)
    {
        ToastText.Text = $"✓ {message}";
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void OnTargetDesktopClick(object sender, RoutedEventArgs e)
    {
        _targetKind = LibraryTargetKind.Desktop;
        UpdateTargetButtons();
        RebuildGallery();
    }

    private void OnTargetSidebarClick(object sender, RoutedEventArgs e)
    {
        _targetKind = LibraryTargetKind.Sidebar;
        UpdateTargetButtons();
        RebuildGallery();
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => RebuildGallery();
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
