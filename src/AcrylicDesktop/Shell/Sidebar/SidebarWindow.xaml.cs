using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Native;
using AcrylicDesktop.Shell.Settings;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Shell.Sidebar;

/// <summary>
/// macOS-Notification-Center style Acrylic sidebar that slides smoothly from the right edge
/// of whichever monitor the mouse cursor is currently on, managing ordered widget instances
/// backed by the shared DataSources.
/// </summary>
public partial class SidebarWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly MonitorService _monitorService;
    private readonly WidgetRegistry _widgetRegistry;
    private readonly WidgetDataProvider _dataProvider;

    private MonitorInfoModel? _activeMonitor;
    private int _animStartLeftPx;
    private int _animTargetLeftPx;
    private int _animTopPx;
    private int _animWidthPx;
    private int _animHeightPx;
    private bool _isAnimating;
    private bool _isOpening;
    private bool _isOpen;
    private bool _isEditing;
    private bool _suppressDeactivate;
    private DateTime _openedAtUtc;
    private readonly Stopwatch _animWatch = new();
    private const double AnimationDurationMs = 210.0;

    public event EventHandler? OpenSoftwareSettingsRequested;
    public event EventHandler? OpenWidgetLibraryRequested;
    public event EventHandler? WidgetsChanged;

    public SidebarWindow(
        SettingsService settingsService,
        ThemeService themeService,
        MonitorService monitorService,
        WidgetRegistry widgetRegistry,
        WidgetDataProvider dataProvider)
    {
        _settingsService = settingsService;
        _themeService = themeService;
        _monitorService = monitorService;
        _widgetRegistry = widgetRegistry;
        _dataProvider = dataProvider;

        InitializeComponent();
        _themeService.ThemeChanged += OnThemeChanged;
    }

    public void Toggle()
    {
        if (_isOpen || (_isAnimating && _isOpening))
        {
            SlideOutAndHide();
        }
        else
        {
            SlideInOnCursorMonitor();
        }
    }

    public void SlideInOnCursorMonitor()
    {
        var monitor = _monitorService.GetMonitorAtCursor()
                      ?? _monitorService.Monitors.FirstOrDefault(m => m.IsPrimary)
                      ?? _monitorService.Monitors.FirstOrDefault();
        if (monitor == null) return;

        _activeMonitor = monitor;
        SubtitleText.Text = $"按 {_settingsService.Current.Sidebar.Hotkey} 或 Esc 收起";
        RebuildWidgetViews();

        double scale = monitor.ScaleFactor;
        int widthDip = Math.Clamp(_settingsService.Current.Sidebar.Width, 360, 420);
        int marginPx = (int)Math.Round(12 * scale);

        _animWidthPx = (int)Math.Round(widthDip * scale);
        _animHeightPx = Math.Max(240, monitor.WorkArea.Height - marginPx * 2);
        _animTopPx = monitor.WorkArea.Top + marginPx;
        _animTargetLeftPx = monitor.WorkArea.Right - _animWidthPx - marginPx;
        _animStartLeftPx = _animTargetLeftPx + (int)Math.Round(56 * scale);

        _openedAtUtc = DateTime.UtcNow;
        _isOpening = true;
        _isOpen = true;

        Opacity = 0.0;
        if (!IsVisible)
        {
            Show();
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        ApplyAcrylic();
        NativeDesktopHelper.SetBoundsPhysical(hwnd, _animStartLeftPx, _animTopPx, _animWidthPx, _animHeightPx, keepBottom: false);
        Activate();
        StartSlideAnimation();
    }

    public void SlideOutAndHide()
    {
        if (!IsVisible || (!_isOpen && !_isOpening)) return;

        _isOpening = false;
        _isOpen = false;
        _isEditing = false;
        UpdateEditButtonVisual();

        if (_activeMonitor == null)
        {
            Hide();
            return;
        }

        double scale = _activeMonitor.ScaleFactor;
        _animStartLeftPx = _animTargetLeftPx;
        _animTargetLeftPx = _animTargetLeftPx + (int)Math.Round(56 * scale);
        StartSlideAnimation();
    }

    public void AddWidgetInstance(string widgetType, int heightDip = 136)
    {
        if (_widgetRegistry.Get(widgetType) == null) return;

        _settingsService.Update(cfg =>
        {
            cfg.Sidebar.Widgets.Add(new SidebarWidgetItemConfig
            {
                Id = Guid.NewGuid().ToString("N"),
                WidgetType = widgetType,
                HeightDip = Math.Clamp(heightDip, 100, 320)
            });
        });

        RefreshConfiguredWidgets();
        WidgetsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveWidgetInstance(string instanceId)
    {
        bool changed = false;
        _settingsService.Update(cfg =>
        {
            changed = cfg.Sidebar.Widgets.RemoveAll(w => string.Equals(w.Id, instanceId, StringComparison.OrdinalIgnoreCase)) > 0;
        });

        if (changed)
        {
            RefreshConfiguredWidgets();
            WidgetsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void MoveWidgetInstance(string instanceId, int delta)
    {
        bool moved = false;
        _settingsService.Update(cfg =>
        {
            var list = cfg.Sidebar.Widgets;
            int idx = list.FindIndex(w => string.Equals(w.Id, instanceId, StringComparison.OrdinalIgnoreCase));
            int targetIdx = idx + delta;
            if (idx >= 0 && targetIdx >= 0 && targetIdx < list.Count)
            {
                (list[idx], list[targetIdx]) = (list[targetIdx], list[idx]);
                moved = true;
            }
        });

        if (moved)
        {
            RefreshConfiguredWidgets();
            WidgetsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ConfigureWidgetCity(string instanceId)
    {
        var item = _settingsService.Current.Sidebar.Widgets
            .FirstOrDefault(w => string.Equals(w.Id, instanceId, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;

        _suppressDeactivate = true;
        try
        {
            var dialog = new WidgetCityDialog(_themeService, item.CustomCity);
            dialog.ShowDialog();
            if (dialog.WasAccepted)
            {
                _settingsService.Update(_ => item.CustomCity = dialog.ResultCity);
                RefreshConfiguredWidgets();
                WidgetsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            _suppressDeactivate = false;
            if (_isOpen && IsVisible) Activate();
        }
    }

    public void RefreshConfiguredWidgets()
    {
        SubtitleText.Text = $"按 {_settingsService.Current.Sidebar.Hotkey} 或 Esc 收起";
        if (IsVisible)
        {
            RebuildWidgetViews();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyAcrylic();
    }

    protected override void OnClosed(EventArgs e)
    {
        StopSlideAnimation();
        _themeService.ThemeChanged -= OnThemeChanged;
        base.OnClosed(e);
    }

    private void OnThemeChanged(object? sender, bool isDark)
    {
        if (IsVisible)
        {
            ApplyAcrylic();
        }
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

    private void StartSlideAnimation()
    {
        StopSlideAnimation();
        _isAnimating = true;
        _animWatch.Restart();
        CompositionTarget.Rendering += OnAnimationFrame;
    }

    private void StopSlideAnimation()
    {
        if (_isAnimating)
        {
            CompositionTarget.Rendering -= OnAnimationFrame;
            _isAnimating = false;
        }
        _animWatch.Stop();
    }

    private void OnAnimationFrame(object? sender, EventArgs e)
    {
        double t = Math.Clamp(_animWatch.Elapsed.TotalMilliseconds / AnimationDurationMs, 0.0, 1.0);
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

        int currentLeft = (int)Math.Round(_animStartLeftPx + (_animTargetLeftPx - _animStartLeftPx) * eased);
        Opacity = _isOpening ? eased : 1.0 - eased;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeDesktopHelper.SetBoundsPhysical(hwnd, currentLeft, _animTopPx, _animWidthPx, _animHeightPx, keepBottom: false);
        }

        if (t >= 1.0)
        {
            Opacity = _isOpening ? 1.0 : 0.0;
            StopSlideAnimation();
            if (!_isOpening)
            {
                Hide();
            }
        }
    }

    private void RebuildWidgetViews()
    {
        WidgetsStack.Children.Clear();
        string monitorId = _activeMonitor?.StableId ?? "sidebar";
        var items = _settingsService.Current.Sidebar.Widgets;

        var btnStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;
        var accentBrush = Application.Current?.TryFindResource("AccentBrush") as Brush;

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var def = _widgetRegistry.Get(item.WidgetType);
            if (def == null) continue;

            var view = def.CreateView(new WidgetContext(monitorId, item.Id, item.CustomCity, _dataProvider));
            view.Height = Math.Clamp(item.HeightDip, 100, 320);

            if (!_isEditing)
            {
                view.Margin = new Thickness(0, 0, 0, 12);
                WidgetsStack.Children.Add(view);
                continue;
            }

            var container = new System.Windows.Controls.Grid { Margin = new Thickness(0, 0, 0, 12) };
            container.Children.Add(view);

            var editBorder = new Border
            {
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                IsHitTestVisible = false
            };
            container.Children.Add(editBorder);

            var toolbar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(6)
            };

            string capturedId = item.Id;

            if (i > 0)
            {
                var upBtn = new Button { Content = "↑", Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 0), Style = btnStyle, ToolTip = "上移" };
                upBtn.Click += (_, _) => MoveWidgetInstance(capturedId, -1);
                toolbar.Children.Add(upBtn);
            }

            if (i < items.Count - 1)
            {
                var downBtn = new Button { Content = "↓", Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 0), Style = btnStyle, ToolTip = "下移" };
                downBtn.Click += (_, _) => MoveWidgetInstance(capturedId, 1);
                toolbar.Children.Add(downBtn);
            }

            if (def.SupportsCustomCity)
            {
                var cityBtn = new Button { Content = "⚙", Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 0), Style = btnStyle, ToolTip = "独立城市设置" };
                cityBtn.Click += (_, _) => ConfigureWidgetCity(capturedId);
                toolbar.Children.Add(cityBtn);
            }

            var removeBtn = new Button { Content = "✕", Width = 24, Height = 24, Padding = new Thickness(0), Style = btnStyle, ToolTip = "从侧边栏移除" };
            removeBtn.Click += (_, _) => RemoveWidgetInstance(capturedId);
            toolbar.Children.Add(removeBtn);

            container.Children.Add(toolbar);
            WidgetsStack.Children.Add(container);
        }

        if (WidgetsStack.Children.Count == 0)
        {
            WidgetsStack.Children.Add(new TextBlock
            {
                Text = "侧边栏暂无组件，点击右上角“+ 组件库”添加你需要的卡片。",
                FontSize = 13,
                Foreground = Application.Current?.TryFindResource("SecondaryTextBrush") as Brush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 24, 4, 0)
            });
        }
    }

    private void UpdateEditButtonVisual()
    {
        EditToggleBtn.Content = _isEditing ? "完成" : "编辑";
    }

    private void OnToggleEditClick(object sender, RoutedEventArgs e)
    {
        _isEditing = !_isEditing;
        UpdateEditButtonVisual();
        RebuildWidgetViews();
    }

    private void OnOpenLibraryClick(object sender, RoutedEventArgs e)
    {
        SlideOutAndHide();
        OpenWidgetLibraryRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        SlideOutAndHide();
        OpenSoftwareSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => SlideOutAndHide();

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SlideOutAndHide();
            e.Handled = true;
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_suppressDeactivate) return;

        if ((DateTime.UtcNow - _openedAtUtc).TotalMilliseconds < 180)
        {
            return;
        }

        if (_isOpen)
        {
            SlideOutAndHide();
        }
    }
}
