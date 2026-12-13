using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Grid;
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

    private SidebarGridMetrics _metrics;
    private double _lastViewportWidth;
    private Border? _snapHighlightRect;
    private Border? _liveOutlineRect;

    private string? _draggingWidgetId;
    private FrameworkElement? _draggingContainer;
    private UIElement? _dragCaptureElement;
    private Point _dragStartMousePos;
    private DipRect _dragStartRect;
    private (int Column, int Row, int ColumnSpan, int RowSpan) _pendingDragSlot;

    private string? _resizingWidgetId;
    private UIElement? _resizeCaptureElement;
    private Point _resizeStartMousePos;
    private DipRect _resizeStartRect;
    private (int Column, int Row, int ColumnSpan, int RowSpan) _pendingResizeSlot;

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

    public void SlideInInEditMode()
    {
        _isEditing = true;
        UpdateEditButtonVisual();
        SlideInOnCursorMonitor();
    }

    public void SlideInOnCursorMonitor()
    {
        var monitor = _monitorService.GetMonitorAtCursor()
                      ?? _monitorService.Monitors.FirstOrDefault(m => m.IsPrimary)
                      ?? _monitorService.Monitors.FirstOrDefault();
        if (monitor == null) return;

        _activeMonitor = monitor;
        UpdateSubtitleText();
        double scale = monitor.ScaleFactor;
        int widthDip = Math.Clamp(_settingsService.Current.Sidebar.Width, 360, 460);
        int marginPx = (int)Math.Round(12 * scale);

        _animWidthPx = (int)Math.Round(widthDip * scale);
        _animHeightPx = Math.Max(240, monitor.WorkArea.Height - marginPx * 2);
        _animTopPx = monitor.WorkArea.Top + marginPx;
        _animTargetLeftPx = monitor.WorkArea.Right - _animWidthPx - marginPx;
        _animStartLeftPx = _animTargetLeftPx + (int)Math.Round(56 * scale);

        // Set DIP dimensions before Show() so WPF never performs an initial measure at default 1536px width
        Width = widthDip;
        Height = _animHeightPx / scale;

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
        RebuildWidgetViews();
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

    public void AddWidgetInstance(string widgetType, int? columnSpan = null, int? rowSpan = null)
    {
        var def = _widgetRegistry.Get(widgetType);
        if (def == null) return;

        _settingsService.Update(cfg =>
        {
            int cols = Math.Clamp(cfg.Sidebar.Columns, 2, 4);
            int desiredColSpan = Math.Clamp(columnSpan ?? def.DefaultColumnSpan, 1, cols);
            int desiredRowSpan = Math.Clamp(rowSpan ?? def.DefaultRowSpan, 1, 6);

            var slot = GridLayoutEngine.FindNearestSidebarSlot(
                cols,
                desiredCol: 0,
                desiredRow: 0,
                desiredColSpan: desiredColSpan,
                desiredRowSpan: desiredRowSpan,
                cfg.Sidebar.Widgets);

            cfg.Sidebar.Widgets.Add(new SidebarWidgetItemConfig
            {
                Id = Guid.NewGuid().ToString("N"),
                WidgetType = widgetType,
                Column = slot.Column,
                Row = slot.Row,
                ColumnSpan = slot.ColumnSpan,
                RowSpan = slot.RowSpan,
                HeightDip = slot.RowSpan * 136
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

    public void ApplyGridConfig(int columns, int cellGap)
    {
        _settingsService.Update(cfg =>
        {
            cfg.Sidebar.Columns = Math.Clamp(columns, 2, 4);
            cfg.Sidebar.CellGap = Math.Clamp(cellGap, 0, 24);
            GridLayoutEngine.RealignSidebarWidgets(cfg.Sidebar.Columns, cfg.Sidebar.Widgets);
        });

        RefreshConfiguredWidgets();
        WidgetsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RealignGrid()
    {
        _settingsService.Update(cfg =>
        {
            GridLayoutEngine.RealignSidebarWidgets(cfg.Sidebar.Columns, cfg.Sidebar.Widgets);
        });

        RefreshConfiguredWidgets();
        WidgetsChanged?.Invoke(this, EventArgs.Empty);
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
        UpdateSubtitleText();
        if (IsVisible)
        {
            if (_activeMonitor != null && !_isAnimating)
            {
                double scale = _activeMonitor.ScaleFactor;
                int widthDip = Math.Clamp(_settingsService.Current.Sidebar.Width, 360, 460);
                int marginPx = (int)Math.Round(12 * scale);
                _animWidthPx = (int)Math.Round(widthDip * scale);
                _animTargetLeftPx = _activeMonitor.WorkArea.Right - _animWidthPx - marginPx;
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    NativeDesktopHelper.SetBoundsPhysical(hwnd, _animTargetLeftPx, _animTopPx, _animWidthPx, _animHeightPx, keepBottom: false);
                }
            }
            RebuildWidgetViews();
        }
    }

    private void UpdateSubtitleText()
    {
        SubtitleText.Text = _isEditing
            ? "拖拽移动位置 · 右下角调大小"
            : $"按 {_settingsService.Current.Sidebar.Hotkey} 或 Esc 收起";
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
            RebuildWidgetViews();
            InvalidateVisual();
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
        CancelActiveDragOrResize();
        WidgetsCanvas.Children.Clear();
        _snapHighlightRect = null;
        _liveOutlineRect = null;

        var sidebarCfg = _settingsService.Current.Sidebar;
        var items = sidebarCfg.Widgets;
        string monitorId = _activeMonitor?.StableId ?? "sidebar";

        double maxInteriorWidth = Math.Clamp(sidebarCfg.Width, 360, 460) - 34.0;
        double vpW = WidgetsScrollViewer.ViewportWidth;
        double usableWidth = vpW > 60 && vpW <= maxInteriorWidth + 2.0
            ? vpW
            : maxInteriorWidth;
        _lastViewportWidth = usableWidth;

        int widgetBottomRow = 0;
        foreach (var w in items)
        {
            widgetBottomRow = Math.Max(widgetBottomRow, Math.Max(0, w.Row) + Math.Max(1, w.RowSpan));
        }

        int minRows = _isEditing ? Math.Max(5, widgetBottomRow + 2) : Math.Max(1, widgetBottomRow);
        _metrics = GridLayoutEngine.ComputeSidebarMetrics(
            usableWidth,
            sidebarCfg.Columns,
            sidebarCfg.CellGap,
            widgetBottomRow,
            minVisibleRows: minRows);

        WidgetsCanvas.Width = usableWidth;
        double canvasHeight = items.Count == 0 && !_isEditing
            ? 120
            : _metrics.Rows * _metrics.CellSize + Math.Max(0, _metrics.Rows - 1) * _metrics.Gap;
        WidgetsCanvas.Height = Math.Max(40, canvasHeight);

        EmptyStateText.Visibility = items.Count == 0 && !_isEditing ? Visibility.Visible : Visibility.Collapsed;

        var btnStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;
        var accentBrush = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
        var badgeBrush = Application.Current?.TryFindResource("BadgeBackgroundBrush") as Brush ?? Brushes.Transparent;
        var cellFill = Application.Current?.TryFindResource("GridCellFillBrush") as Brush ?? Brushes.Transparent;
        var lineBrush = Application.Current?.TryFindResource("GridLineBrush") as Brush ?? Brushes.Gray;
        var highlightFill = Application.Current?.TryFindResource("GridHighlightFillBrush") as Brush ?? cellFill;

        if (_isEditing)
        {
            for (int r = 0; r < _metrics.Rows; r++)
            {
                for (int c = 0; c < _metrics.Columns; c++)
                {
                    var cellBounds = GridLayoutEngine.GetSidebarCellBoundsDip(_metrics, c, r, 1, 1);
                    var cellBorder = new Border
                    {
                        Width = cellBounds.Width,
                        Height = cellBounds.Height,
                        Background = cellFill,
                        BorderBrush = lineBrush,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        IsHitTestVisible = false
                    };
                    Canvas.SetLeft(cellBorder, cellBounds.Left);
                    Canvas.SetTop(cellBorder, cellBounds.Top);
                    Panel.SetZIndex(cellBorder, 0);
                    WidgetsCanvas.Children.Add(cellBorder);
                }
            }

            _snapHighlightRect = new Border
            {
                Background = highlightFill,
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            Panel.SetZIndex(_snapHighlightRect, 50);
            WidgetsCanvas.Children.Add(_snapHighlightRect);

            _liveOutlineRect = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Opacity = 0.72,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            Panel.SetZIndex(_liveOutlineRect, 90);
            WidgetsCanvas.Children.Add(_liveOutlineRect);
        }

        foreach (var item in items)
        {
            var def = _widgetRegistry.Get(item.WidgetType);
            if (def == null) continue;

            var bounds = GridLayoutEngine.GetSidebarCellBoundsDip(
                _metrics,
                item.Column,
                item.Row,
                item.ColumnSpan,
                item.RowSpan);

            var view = def.CreateView(new WidgetContext(monitorId, item.Id, item.CustomCity, _dataProvider));
            view.Width = bounds.Width;
            view.Height = bounds.Height;

            if (!_isEditing)
            {
                Canvas.SetLeft(view, bounds.Left);
                Canvas.SetTop(view, bounds.Top);
                Panel.SetZIndex(view, 10);
                WidgetsCanvas.Children.Add(view);
                continue;
            }

            var container = new System.Windows.Controls.Grid
            {
                Width = bounds.Width,
                Height = bounds.Height
            };
            container.Children.Add(view);

            var dragOverlay = new Border
            {
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                CornerRadius = new CornerRadius(8)
            };
            string capturedId = item.Id;
            dragOverlay.MouseLeftButtonDown += (s, e) => BeginWidgetDrag(capturedId, container, dragOverlay, bounds, e);
            dragOverlay.MouseMove += (_, e) => ContinueWidgetDrag(e);
            dragOverlay.MouseLeftButtonUp += (_, e) => CommitWidgetDrag(e);
            dragOverlay.LostMouseCapture += (_, _) => CancelWidgetDragVisual();
            container.Children.Add(dragOverlay);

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

            if (def.SupportsCustomCity)
            {
                var cityBtn = new Button
                {
                    Content = "⚙",
                    FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI"),
                    FontSize = 11,
                    Width = 22,
                    Height = 22,
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 4, 0),
                    Style = btnStyle,
                    ToolTip = "独立城市设置"
                };
                cityBtn.Click += (_, _) => ConfigureWidgetCity(capturedId);
                toolbar.Children.Add(cityBtn);
            }

            var removeBtn = new Button
            {
                Content = "✕",
                FontSize = 10,
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                Style = btnStyle,
                ToolTip = "从侧边栏移除"
            };
            removeBtn.Click += (_, _) => RemoveWidgetInstance(capturedId);
            toolbar.Children.Add(removeBtn);
            container.Children.Add(toolbar);

            var resizeGrip = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(4),
                Background = badgeBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(4),
                Cursor = Cursors.SizeNWSE,
                ToolTip = "拖动调整卡片大小",
                Child = new TextBlock
                {
                    Text = "◢",
                    Foreground = accentBrush,
                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 2, 0, 0)
                }
            };
            resizeGrip.MouseLeftButtonDown += (_, e) => BeginWidgetResize(capturedId, resizeGrip, bounds, e);
            resizeGrip.MouseMove += (_, e) => ContinueWidgetResize(e);
            resizeGrip.MouseLeftButtonUp += (_, e) => CommitWidgetResize(e);
            resizeGrip.LostMouseCapture += (_, _) => CancelWidgetResizeVisual();
            container.Children.Add(resizeGrip);

            Canvas.SetLeft(container, bounds.Left);
            Canvas.SetTop(container, bounds.Top);
            Panel.SetZIndex(container, 10);
            WidgetsCanvas.Children.Add(container);
        }
    }

    private void BeginWidgetDrag(
        string widgetId,
        FrameworkElement container,
        UIElement captureElement,
        DipRect startBounds,
        MouseButtonEventArgs e)
    {
        if (!_isEditing || e.ChangedButton != MouseButton.Left) return;

        var item = _settingsService.Current.Sidebar.Widgets
            .FirstOrDefault(w => string.Equals(w.Id, widgetId, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;

        _draggingWidgetId = widgetId;
        _draggingContainer = container;
        _dragCaptureElement = captureElement;
        _dragStartMousePos = e.GetPosition(WidgetsCanvas);
        _dragStartRect = startBounds;
        _pendingDragSlot = (item.Column, item.Row, item.ColumnSpan, item.RowSpan);

        Panel.SetZIndex(container, 100);
        UpdateSnapHighlight(_pendingDragSlot);
        captureElement.CaptureMouse();
        e.Handled = true;
    }

    private void ContinueWidgetDrag(MouseEventArgs e)
    {
        if (_draggingWidgetId == null || _draggingContainer == null) return;

        var item = _settingsService.Current.Sidebar.Widgets
            .FirstOrDefault(w => string.Equals(w.Id, _draggingWidgetId, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;

        Point pos = e.GetPosition(WidgetsCanvas);
        double proposedLeft = Math.Clamp(_dragStartRect.Left + (pos.X - _dragStartMousePos.X), 0, Math.Max(0, WidgetsCanvas.Width - _dragStartRect.Width));
        double proposedTop = Math.Max(0, _dragStartRect.Top + (pos.Y - _dragStartMousePos.Y));

        Canvas.SetLeft(_draggingContainer, proposedLeft);
        Canvas.SetTop(_draggingContainer, proposedTop);

        var (snapCol, snapRow) = GridLayoutEngine.SnapSidebarDragToGrid(_metrics, proposedLeft, proposedTop, item.ColumnSpan, item.RowSpan);
        _pendingDragSlot = GridLayoutEngine.FindNearestSidebarSlot(
            _metrics.Columns,
            snapCol,
            snapRow,
            item.ColumnSpan,
            item.RowSpan,
            _settingsService.Current.Sidebar.Widgets,
            excludeWidgetId: item.Id);

        UpdateSnapHighlight(_pendingDragSlot);
    }

    private void CommitWidgetDrag(MouseButtonEventArgs e)
    {
        if (_draggingWidgetId == null) return;

        string widgetId = _draggingWidgetId;
        var slot = _pendingDragSlot;

        _draggingWidgetId = null;
        if (_dragCaptureElement?.IsMouseCaptured == true)
        {
            _dragCaptureElement.ReleaseMouseCapture();
        }
        _dragCaptureElement = null;
        _draggingContainer = null;

        HideDragAndResizeIndicators();
        e.Handled = true;

        _settingsService.Update(cfg =>
        {
            var item = cfg.Sidebar.Widgets.FirstOrDefault(w => string.Equals(w.Id, widgetId, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                item.Column = slot.Column;
                item.Row = slot.Row;
                item.ColumnSpan = slot.ColumnSpan;
                item.RowSpan = slot.RowSpan;
            }
        });

        RebuildWidgetViews();
        WidgetsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CancelWidgetDragVisual()
    {
        if (_draggingWidgetId == null) return;
        _draggingWidgetId = null;
        _dragCaptureElement = null;
        _draggingContainer = null;
        HideDragAndResizeIndicators();
        RebuildWidgetViews();
    }

    private void BeginWidgetResize(
        string widgetId,
        UIElement captureElement,
        DipRect startBounds,
        MouseButtonEventArgs e)
    {
        if (!_isEditing || e.ChangedButton != MouseButton.Left) return;

        var item = _settingsService.Current.Sidebar.Widgets
            .FirstOrDefault(w => string.Equals(w.Id, widgetId, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;

        _resizingWidgetId = widgetId;
        _resizeCaptureElement = captureElement;
        _resizeStartMousePos = e.GetPosition(WidgetsCanvas);
        _resizeStartRect = startBounds;
        _pendingResizeSlot = (item.Column, item.Row, item.ColumnSpan, item.RowSpan);

        if (_liveOutlineRect != null)
        {
            Canvas.SetLeft(_liveOutlineRect, startBounds.Left);
            Canvas.SetTop(_liveOutlineRect, startBounds.Top);
            _liveOutlineRect.Width = startBounds.Width;
            _liveOutlineRect.Height = startBounds.Height;
            _liveOutlineRect.Visibility = Visibility.Visible;
        }
        UpdateSnapHighlight(_pendingResizeSlot);

        captureElement.CaptureMouse();
        e.Handled = true;
    }

    private void ContinueWidgetResize(MouseEventArgs e)
    {
        if (_resizingWidgetId == null) return;

        var item = _settingsService.Current.Sidebar.Widgets
            .FirstOrDefault(w => string.Equals(w.Id, _resizingWidgetId, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;

        Point pos = e.GetPosition(WidgetsCanvas);
        double maxW = Math.Max(_metrics.CellSize, WidgetsCanvas.Width - _resizeStartRect.Left);
        double maxH = _metrics.CellSize * 6 + _metrics.Gap * 5;
        double proposedW = Math.Clamp(_resizeStartRect.Width + (pos.X - _resizeStartMousePos.X), _metrics.CellSize * 0.65, maxW);
        double proposedH = Math.Clamp(_resizeStartRect.Height + (pos.Y - _resizeStartMousePos.Y), _metrics.CellSize * 0.65, maxH);

        if (_liveOutlineRect != null)
        {
            _liveOutlineRect.Width = proposedW;
            _liveOutlineRect.Height = proposedH;
            _liveOutlineRect.Visibility = Visibility.Visible;
        }

        var (spanC, spanR) = GridLayoutEngine.SnapSidebarResizeToGrid(_metrics, item.Column, proposedW, proposedH);
        _pendingResizeSlot = GridLayoutEngine.FindNearestSidebarSlot(
            _metrics.Columns,
            item.Column,
            item.Row,
            spanC,
            spanR,
            _settingsService.Current.Sidebar.Widgets,
            excludeWidgetId: item.Id);

        UpdateSnapHighlight(_pendingResizeSlot);
    }

    private void CommitWidgetResize(MouseButtonEventArgs e)
    {
        if (_resizingWidgetId == null) return;

        string widgetId = _resizingWidgetId;
        var slot = _pendingResizeSlot;

        _resizingWidgetId = null;
        if (_resizeCaptureElement?.IsMouseCaptured == true)
        {
            _resizeCaptureElement.ReleaseMouseCapture();
        }
        _resizeCaptureElement = null;

        HideDragAndResizeIndicators();
        e.Handled = true;

        _settingsService.Update(cfg =>
        {
            var item = cfg.Sidebar.Widgets.FirstOrDefault(w => string.Equals(w.Id, widgetId, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                item.Column = slot.Column;
                item.Row = slot.Row;
                item.ColumnSpan = slot.ColumnSpan;
                item.RowSpan = slot.RowSpan;
            }
        });

        RebuildWidgetViews();
        WidgetsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CancelWidgetResizeVisual()
    {
        if (_resizingWidgetId == null) return;
        _resizingWidgetId = null;
        _resizeCaptureElement = null;
        HideDragAndResizeIndicators();
    }

    private void CancelActiveDragOrResize()
    {
        _draggingWidgetId = null;
        if (_dragCaptureElement?.IsMouseCaptured == true)
        {
            _dragCaptureElement.ReleaseMouseCapture();
        }
        _dragCaptureElement = null;
        _draggingContainer = null;

        _resizingWidgetId = null;
        if (_resizeCaptureElement?.IsMouseCaptured == true)
        {
            _resizeCaptureElement.ReleaseMouseCapture();
        }
        _resizeCaptureElement = null;
    }

    private void UpdateSnapHighlight((int Column, int Row, int ColumnSpan, int RowSpan) slot)
    {
        if (_snapHighlightRect == null) return;

        var rect = GridLayoutEngine.GetSidebarCellBoundsDip(_metrics, slot.Column, slot.Row, slot.ColumnSpan, slot.RowSpan);
        Canvas.SetLeft(_snapHighlightRect, rect.Left);
        Canvas.SetTop(_snapHighlightRect, rect.Top);
        _snapHighlightRect.Width = rect.Width;
        _snapHighlightRect.Height = rect.Height;
        _snapHighlightRect.Visibility = Visibility.Visible;
    }

    private void HideDragAndResizeIndicators()
    {
        if (_snapHighlightRect != null) _snapHighlightRect.Visibility = Visibility.Collapsed;
        if (_liveOutlineRect != null) _liveOutlineRect.Visibility = Visibility.Collapsed;
    }

    private void OnScrollViewerScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!IsVisible || Math.Abs(e.ViewportWidthChange) < 0.5) return;
        double maxInteriorWidth = Math.Clamp(_settingsService.Current.Sidebar.Width, 360, 460) - 34.0;
        double vpWidth = WidgetsScrollViewer.ViewportWidth;
        if (vpWidth > 60 && vpWidth <= maxInteriorWidth + 2.0 && Math.Abs(vpWidth - _lastViewportWidth) > 0.5)
        {
            RebuildWidgetViews();
        }
    }

    private void UpdateEditButtonVisual()
    {
        EditToggleBtn.Content = _isEditing ? "完成" : "编辑";
        UpdateSubtitleText();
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
