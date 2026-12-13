using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Grid;
using AcrylicDesktop.Shell.Native;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Shell.Desktop;

public sealed record WidgetDragPreviewEventArgs(
    string WidgetId,
    string SourceMonitorId,
    int ProposedLeftPx,
    int ProposedTopPx,
    int WidthPx,
    int HeightPx,
    bool IsCommit);

public sealed record WidgetResizePreviewEventArgs(
    string WidgetId,
    string MonitorId,
    int ProposedWidthPx,
    int ProposedHeightPx,
    bool IsCommit);

internal sealed record HostedMonitorWidget(
    WidgetPlacementConfig Placement,
    IWidgetDefinition Definition,
    FrameworkElement WidgetView);

/// <summary>
/// Single flat per-monitor desktop surface (AllowsTransparency, zero DWM shadow) hosting all widgets
/// on that monitor at the same Z-order level, paired with a Windows.UI.Composition Acrylic backdrop layer.
/// </summary>
public partial class DesktopCanvasWindow : Window
{
    private sealed class HostedWidgetEntry
    {
        public required string WidgetId { get; init; }
        public required FrameworkElement WidgetView { get; init; }
        public required System.Windows.Controls.Grid Container { get; init; }
        public required System.Windows.Controls.Grid EditChrome { get; init; }
        public required Button SettingsButton { get; init; }
        public PixelRect LastBoundsPx { get; set; }
    }

    private readonly ThemeService _themeService;
    private readonly MonitorService _monitorService;
    private readonly Dictionary<string, HostedWidgetEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Border> _gridCellBorders = [];
    private Border? _highlightRect;
    private Border? _liveOutlineRect;

    private MonitorInfoModel _monitor;
    private GridConfig _gridConfig;
    private bool _isLocked;
    private bool _isSyncingZOrder;
    private HwndSource? _hwndSource;
    private DesktopBackdropLayer? _backdropLayer;

    private string? _draggingWidgetId;
    private string? _resizingWidgetId;
    private Win32Interop.POINT _dragStartCursorPx;
    private PixelRect _dragStartBoundsPx;
    private int _lastDragLeftPx;
    private int _lastDragTopPx;
    private int _lastResizeWidthPx;
    private int _lastResizeHeightPx;

    public string MonitorStableId => _monitor.StableId;
    public int WidgetCount => _entries.Count;

    public event EventHandler<WidgetDragPreviewEventArgs>? DragPreviewRequested;
    public event EventHandler<WidgetResizePreviewEventArgs>? ResizePreviewRequested;
    public event EventHandler<string>? RemoveWidgetRequested;
    public event EventHandler<(string WidgetId, FrameworkElement View)>? ConfigureWidgetCityRequested;
    public event EventHandler<bool>? LockModeToggleRequested;
    public event EventHandler? OpenSidebarRequested;
    public event EventHandler<string>? OpenWidgetLibraryRequested;
    public event EventHandler? OpenSoftwareSettingsRequested;
    public event EventHandler? ExitRequested;

    public DesktopCanvasWindow(
        MonitorInfoModel monitor,
        GridConfig gridConfig,
        bool isLocked,
        ThemeService themeService,
        MonitorService monitorService)
    {
        _monitor = monitor;
        _gridConfig = gridConfig;
        _isLocked = isLocked;
        _themeService = themeService;
        _monitorService = monitorService;

        InitializeComponent();
        Width = monitor.WorkArea.Width / monitor.ScaleFactor;
        Height = monitor.WorkArea.Height / monitor.ScaleFactor;
        EnsureOverlayIndicators();
    }

    internal void SyncMonitorLayout(
        MonitorInfoModel monitor,
        GridConfig gridConfig,
        bool isLocked,
        IReadOnlyList<HostedMonitorWidget> widgets)
    {
        _monitor = monitor;
        _gridConfig = gridConfig;
        bool lockChanged = _isLocked != isLocked;
        _isLocked = isLocked;

        double scale = monitor.ScaleFactor;
        RootCanvas.Width = monitor.WorkArea.Width / scale;
        RootCanvas.Height = monitor.WorkArea.Height / scale;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            if (lockChanged)
            {
                NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: isLocked);
            }
            NativeDesktopHelper.SetBoundsPhysical(
                hwnd,
                monitor.WorkArea.Left,
                monitor.WorkArea.Top,
                monitor.WorkArea.Width,
                monitor.WorkArea.Height,
                keepBottom: true);
            _backdropLayer?.UpdateBoundsAndZOrder(monitor.WorkArea, hwnd);
        }

        RebuildGridOverlayVisuals();

        var desiredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var relativeBackdrops = new List<PixelRect>(widgets.Count);

        foreach (var item in widgets)
        {
            desiredIds.Add(item.Placement.Id);

            var boundsPx = GridLayoutEngine.GetCellBoundsPhysical(
                monitor,
                gridConfig,
                item.Placement.Column,
                item.Placement.Row,
                item.Placement.ColumnSpan,
                item.Placement.RowSpan);

            int relLeftPx = boundsPx.Left - monitor.WorkArea.Left;
            int relTopPx = boundsPx.Top - monitor.WorkArea.Top;
            relativeBackdrops.Add(new PixelRect(relLeftPx, relTopPx, relLeftPx + boundsPx.Width, relTopPx + boundsPx.Height));

            if (!_entries.TryGetValue(item.Placement.Id, out var entry))
            {
                entry = CreateWidgetEntry(item);
                _entries[item.Placement.Id] = entry;
                Panel.SetZIndex(entry.Container, 10);
                RootCanvas.Children.Add(entry.Container);
            }

            entry.LastBoundsPx = boundsPx;
            entry.EditChrome.Visibility = isLocked ? Visibility.Collapsed : Visibility.Visible;
            entry.SettingsButton.Visibility = item.Definition.SupportsCustomCity ? Visibility.Visible : Visibility.Collapsed;

            double dipW = boundsPx.Width / scale;
            double dipH = boundsPx.Height / scale;
            entry.Container.Width = dipW;
            entry.Container.Height = dipH;
            Canvas.SetLeft(entry.Container, relLeftPx / scale);
            Canvas.SetTop(entry.Container, relTopPx / scale);
        }

        foreach (string staleId in _entries.Keys.Where(id => !desiredIds.Contains(id)).ToList())
        {
            if (_entries.Remove(staleId, out var removed))
            {
                RootCanvas.Children.Remove(removed.Container);
            }
        }

        _backdropLayer?.UpdateCards(relativeBackdrops, scale, _themeService.GetAcrylicTintColor());
    }

    public void RefreshTheme()
    {
        var relativeBackdrops = _entries.Values
            .Select(e => new PixelRect(
                e.LastBoundsPx.Left - _monitor.WorkArea.Left,
                e.LastBoundsPx.Top - _monitor.WorkArea.Top,
                e.LastBoundsPx.Right - _monitor.WorkArea.Left,
                e.LastBoundsPx.Bottom - _monitor.WorkArea.Top))
            .ToList();

        _backdropLayer?.UpdateCards(relativeBackdrops, _monitor.ScaleFactor, _themeService.GetAcrylicTintColor());
        RebuildGridOverlayVisuals();
    }

    public void EnsureDesktopLayer()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: _isLocked);
        NativeDesktopHelper.SetBoundsPhysical(
            hwnd,
            _monitor.WorkArea.Left,
            _monitor.WorkArea.Top,
            _monitor.WorkArea.Width,
            _monitor.WorkArea.Height,
            keepBottom: true);
        _backdropLayer?.UpdateBoundsAndZOrder(_monitor.WorkArea, hwnd);
    }

    public void ShowDropHighlight(int column, int row, int columnSpan, int rowSpan, PixelRect? liveOutlinePx = null)
    {
        EnsureOverlayIndicators();
        if (_highlightRect == null) return;

        var cellRect = GridLayoutEngine.GetCellBoundsPhysical(_monitor, _gridConfig, column, row, columnSpan, rowSpan);
        double scale = _monitor.ScaleFactor;

        Canvas.SetLeft(_highlightRect, (cellRect.Left - _monitor.WorkArea.Left) / scale);
        Canvas.SetTop(_highlightRect, (cellRect.Top - _monitor.WorkArea.Top) / scale);
        _highlightRect.Width = Math.Max(8, cellRect.Width / scale);
        _highlightRect.Height = Math.Max(8, cellRect.Height / scale);
        _highlightRect.Visibility = Visibility.Visible;

        if (_liveOutlineRect != null)
        {
            if (liveOutlinePx is { Width: > 0, Height: > 0 } outline)
            {
                Canvas.SetLeft(_liveOutlineRect, (outline.Left - _monitor.WorkArea.Left) / scale);
                Canvas.SetTop(_liveOutlineRect, (outline.Top - _monitor.WorkArea.Top) / scale);
                _liveOutlineRect.Width = Math.Max(8, outline.Width / scale);
                _liveOutlineRect.Height = Math.Max(8, outline.Height / scale);
                _liveOutlineRect.Visibility = Visibility.Visible;
            }
            else
            {
                _liveOutlineRect.Visibility = Visibility.Collapsed;
            }
        }
    }

    public void HideDropHighlight()
    {
        if (_highlightRect != null) _highlightRect.Visibility = Visibility.Collapsed;
        if (_liveOutlineRect != null) _liveOutlineRect.Visibility = Visibility.Collapsed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        // Suppress any DWM window shadow or corner shadow on the flat host window
        int ncrp = Win32Interop.DWMNCRP_DISABLED;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int));
        int corner = Win32Interop.DWMWCP_DONOTROUND;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        _backdropLayer = new DesktopBackdropLayer(_monitor.WorkArea);

        NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: _isLocked);
        NativeDesktopHelper.SetBoundsPhysical(
            hwnd,
            _monitor.WorkArea.Left,
            _monitor.WorkArea.Top,
            _monitor.WorkArea.Width,
            _monitor.WorkArea.Height,
            keepBottom: true);
        _backdropLayer.UpdateBoundsAndZOrder(_monitor.WorkArea, hwnd);

        if (_entries.Count > 0)
        {
            RefreshTheme();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        _backdropLayer?.Dispose();
        _backdropLayer = null;
        base.OnClosed(e);
    }

    private HostedWidgetEntry CreateWidgetEntry(HostedMonitorWidget item)
    {
        var container = new System.Windows.Controls.Grid();
        container.Children.Add(item.WidgetView);
        container.ContextMenu = BuildWidgetContextMenu(item);

        var editChrome = new System.Windows.Controls.Grid
        {
            Visibility = _isLocked ? Visibility.Collapsed : Visibility.Visible
        };

        var dragArea = new Border
        {
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)),
            Cursor = Cursors.SizeAll
        };
        dragArea.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");

        string widgetId = item.Placement.Id;
        dragArea.MouseLeftButtonDown += (s, e) => OnDragAreaMouseDown(widgetId, container, (UIElement)s, e);
        dragArea.MouseMove += (_, _) => OnDragAreaMouseMove(widgetId);
        dragArea.MouseLeftButtonUp += (s, e) => OnDragAreaMouseUp(widgetId, container, (UIElement)s, e);
        dragArea.LostMouseCapture += (_, _) => OnDragLostCapture(container);
        editChrome.Children.Add(dragArea);

        var btnStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4)
        };

        var settingsBtn = new Button
        {
            Content = "⚙",
            FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI"),
            Width = 18,
            Height = 18,
            Margin = new Thickness(0, 0, 3, 0),
            Padding = new Thickness(0),
            FontSize = 10,
            Style = btnStyle,
            ToolTip = "独立城市设置",
            Visibility = item.Definition.SupportsCustomCity ? Visibility.Visible : Visibility.Collapsed
        };
        var capturedView = item.WidgetView;
        settingsBtn.Click += (_, _) => ConfigureWidgetCityRequested?.Invoke(this, (widgetId, capturedView));
        toolbar.Children.Add(settingsBtn);

        var removeBtn = new Button
        {
            Content = "✕",
            Width = 18,
            Height = 18,
            Padding = new Thickness(0),
            FontSize = 9.5,
            Style = btnStyle,
            ToolTip = "移除此小组件"
        };
        removeBtn.Click += (_, _) => RemoveWidgetRequested?.Invoke(this, widgetId);
        toolbar.Children.Add(removeBtn);
        editChrome.Children.Add(toolbar);

        var resizeGrip = new Border
        {
            Width = 18,
            Height = 18,
            Margin = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(4),
            Cursor = Cursors.SizeNWSE,
            ToolTip = "拖拽调整大小"
        };
        resizeGrip.SetResourceReference(Border.BackgroundProperty, "BadgeBackgroundBrush");
        var gripGlyph = new TextBlock
        {
            Text = "◢",
            FontSize = 9,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 2, 0, 0)
        };
        gripGlyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        resizeGrip.Child = gripGlyph;

        resizeGrip.MouseLeftButtonDown += (s, e) => OnResizeMouseDown(widgetId, (UIElement)s, e);
        resizeGrip.MouseMove += (_, _) => OnResizeMouseMove(widgetId);
        resizeGrip.MouseLeftButtonUp += (s, e) => OnResizeMouseUp(widgetId, (UIElement)s, e);
        resizeGrip.LostMouseCapture += (_, _) => OnResizeLostCapture();
        editChrome.Children.Add(resizeGrip);

        container.Children.Add(editChrome);

        return new HostedWidgetEntry
        {
            WidgetId = widgetId,
            WidgetView = item.WidgetView,
            Container = container,
            EditChrome = editChrome,
            SettingsButton = settingsBtn
        };
    }

    private ContextMenu BuildWidgetContextMenu(HostedMonitorWidget item)
    {
        var menu = new ContextMenu
        {
            Style = Application.Current?.TryFindResource("FluentContextMenuStyle") as Style
        };
        var itemStyle = Application.Current?.TryFindResource("FluentMenuItemStyle") as Style;
        var sepStyle = Application.Current?.TryFindResource("FluentSeparatorStyle") as Style;

        var sidebarItem = new MenuItem { Header = "打开侧边组件栏", Style = itemStyle };
        sidebarItem.Click += (_, _) => OpenSidebarRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(sidebarItem);

        var editModeItem = new MenuItem { Header = "编辑桌面布局", Style = itemStyle };
        editModeItem.Click += (_, _) => LockModeToggleRequested?.Invoke(this, !_isLocked);
        menu.Items.Add(editModeItem);

        var libraryItem = new MenuItem { Header = "打开小组件库...", Style = itemStyle };
        libraryItem.Click += (_, _) => OpenWidgetLibraryRequested?.Invoke(this, _monitor.StableId);
        menu.Items.Add(libraryItem);

        if (item.Definition.SupportsCustomCity)
        {
            string widgetId = item.Placement.Id;
            var capturedView = item.WidgetView;
            var cityItem = new MenuItem { Header = "设置独立城市...", Style = itemStyle };
            cityItem.Click += (_, _) => ConfigureWidgetCityRequested?.Invoke(this, (widgetId, capturedView));
            menu.Items.Add(cityItem);
        }

        var settingsItem = new MenuItem { Header = "软件设置...", Style = itemStyle };
        settingsItem.Click += (_, _) => OpenSoftwareSettingsRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(settingsItem);

        menu.Items.Add(new Separator { Style = sepStyle });

        string removeId = item.Placement.Id;
        var removeItem = new MenuItem { Header = "移除此小组件", Style = itemStyle };
        removeItem.Click += (_, _) => RemoveWidgetRequested?.Invoke(this, removeId);
        menu.Items.Add(removeItem);

        var exitItem = new MenuItem { Header = "退出", Style = itemStyle };
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(exitItem);

        menu.Opened += (_, _) => editModeItem.IsChecked = !_isLocked;
        return menu;
    }

    private void RebuildGridOverlayVisuals()
    {
        foreach (var border in _gridCellBorders)
        {
            RootCanvas.Children.Remove(border);
        }
        _gridCellBorders.Clear();

        if (_isLocked)
        {
            HideDropHighlight();
            return;
        }

        var m = GridLayoutEngine.ComputeMetrics(_monitor, _gridConfig);
        double scale = _monitor.ScaleFactor;
        var cellFill = Application.Current?.TryFindResource("GridCellFillBrush") as Brush ?? Brushes.Transparent;
        var lineBrush = Application.Current?.TryFindResource("GridLineBrush") as Brush ?? Brushes.Gray;

        for (int r = 0; r < m.Rows; r++)
        {
            for (int c = 0; c < m.Columns; c++)
            {
                var px = GridLayoutEngine.GetCellBoundsPhysical(_monitor, _gridConfig, c, r, 1, 1);
                var cellBorder = new Border
                {
                    Width = Math.Max(4, px.Width / scale),
                    Height = Math.Max(4, px.Height / scale),
                    Background = cellFill,
                    BorderBrush = lineBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(cellBorder, (px.Left - _monitor.WorkArea.Left) / scale);
                Canvas.SetTop(cellBorder, (px.Top - _monitor.WorkArea.Top) / scale);
                Panel.SetZIndex(cellBorder, 0);
                _gridCellBorders.Add(cellBorder);
                RootCanvas.Children.Add(cellBorder);
            }
        }
    }

    private void EnsureOverlayIndicators()
    {
        if (_highlightRect == null)
        {
            _highlightRect = new Border
            {
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _highlightRect.SetResourceReference(Border.BackgroundProperty, "GridHighlightFillBrush");
            _highlightRect.SetResourceReference(Border.BorderBrushProperty, "GridHighlightBorderBrush");
            Panel.SetZIndex(_highlightRect, 50);
            RootCanvas.Children.Add(_highlightRect);
        }

        if (_liveOutlineRect == null)
        {
            _liveOutlineRect = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _liveOutlineRect.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            Panel.SetZIndex(_liveOutlineRect, 90);
            RootCanvas.Children.Add(_liveOutlineRect);
        }
    }

    private void OnDragAreaMouseDown(string widgetId, FrameworkElement container, UIElement captureTarget, MouseButtonEventArgs e)
    {
        if (_isLocked || e.ChangedButton != MouseButton.Left) return;
        if (!_entries.TryGetValue(widgetId, out var entry)) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        _draggingWidgetId = widgetId;
        _dragStartCursorPx = pt;
        _dragStartBoundsPx = entry.LastBoundsPx;
        _lastDragLeftPx = _dragStartBoundsPx.Left;
        _lastDragTopPx = _dragStartBoundsPx.Top;
        container.Opacity = 0.45;
        captureTarget.CaptureMouse();
        e.Handled = true;
    }

    private void OnDragAreaMouseMove(string widgetId)
    {
        if (_draggingWidgetId != widgetId) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        int newLeft = _dragStartBoundsPx.Left + (pt.X - _dragStartCursorPx.X);
        int newTop = _dragStartBoundsPx.Top + (pt.Y - _dragStartCursorPx.Y);
        if (newLeft == _lastDragLeftPx && newTop == _lastDragTopPx) return;

        _lastDragLeftPx = newLeft;
        _lastDragTopPx = newTop;

        DragPreviewRequested?.Invoke(this, new WidgetDragPreviewEventArgs(
            widgetId,
            _monitor.StableId,
            newLeft,
            newTop,
            _dragStartBoundsPx.Width,
            _dragStartBoundsPx.Height,
            IsCommit: false));
    }

    private void OnDragAreaMouseUp(string widgetId, FrameworkElement container, UIElement captureTarget, MouseButtonEventArgs e)
    {
        if (_draggingWidgetId != widgetId) return;
        captureTarget.ReleaseMouseCapture();
        FinishDrag(container);
        e.Handled = true;
    }

    private void OnDragLostCapture(FrameworkElement container)
    {
        if (_draggingWidgetId != null)
        {
            FinishDrag(container);
        }
    }

    private void FinishDrag(FrameworkElement container)
    {
        string? widgetId = _draggingWidgetId;
        _draggingWidgetId = null;
        container.Opacity = 1.0;
        if (widgetId == null) return;

        if (!Win32Interop.GetCursorPos(out var pt))
        {
            pt = _dragStartCursorPx;
        }

        int newLeft = _dragStartBoundsPx.Left + (pt.X - _dragStartCursorPx.X);
        int newTop = _dragStartBoundsPx.Top + (pt.Y - _dragStartCursorPx.Y);

        DragPreviewRequested?.Invoke(this, new WidgetDragPreviewEventArgs(
            widgetId,
            _monitor.StableId,
            newLeft,
            newTop,
            _dragStartBoundsPx.Width,
            _dragStartBoundsPx.Height,
            IsCommit: true));
    }

    private void OnResizeMouseDown(string widgetId, UIElement captureTarget, MouseButtonEventArgs e)
    {
        if (_isLocked || e.ChangedButton != MouseButton.Left) return;
        if (!_entries.TryGetValue(widgetId, out var entry)) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        _resizingWidgetId = widgetId;
        _dragStartCursorPx = pt;
        _dragStartBoundsPx = entry.LastBoundsPx;
        _lastResizeWidthPx = _dragStartBoundsPx.Width;
        _lastResizeHeightPx = _dragStartBoundsPx.Height;
        captureTarget.CaptureMouse();
        e.Handled = true;
    }

    private void OnResizeMouseMove(string widgetId)
    {
        if (_resizingWidgetId != widgetId) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        int newW = Math.Max(80, _dragStartBoundsPx.Width + (pt.X - _dragStartCursorPx.X));
        int newH = Math.Max(80, _dragStartBoundsPx.Height + (pt.Y - _dragStartCursorPx.Y));
        if (newW == _lastResizeWidthPx && newH == _lastResizeHeightPx) return;

        _lastResizeWidthPx = newW;
        _lastResizeHeightPx = newH;

        ResizePreviewRequested?.Invoke(this, new WidgetResizePreviewEventArgs(
            widgetId,
            _monitor.StableId,
            newW,
            newH,
            IsCommit: false));
    }

    private void OnResizeMouseUp(string widgetId, UIElement captureTarget, MouseButtonEventArgs e)
    {
        if (_resizingWidgetId != widgetId) return;
        captureTarget.ReleaseMouseCapture();
        FinishResize();
        e.Handled = true;
    }

    private void OnResizeLostCapture()
    {
        if (_resizingWidgetId != null)
        {
            FinishResize();
        }
    }

    private void FinishResize()
    {
        string? widgetId = _resizingWidgetId;
        _resizingWidgetId = null;
        if (widgetId == null) return;

        if (!Win32Interop.GetCursorPos(out var pt))
        {
            pt = _dragStartCursorPx;
        }

        int newW = Math.Max(80, _dragStartBoundsPx.Width + (pt.X - _dragStartCursorPx.X));
        int newH = Math.Max(80, _dragStartBoundsPx.Height + (pt.Y - _dragStartCursorPx.Y));

        ResizePreviewRequested?.Invoke(this, new WidgetResizePreviewEventArgs(
            widgetId,
            _monitor.StableId,
            newW,
            newH,
            IsCommit: true));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32Interop.WM_MOUSEACTIVATE:
                if (_isLocked)
                {
                    handled = true;
                    return new IntPtr(Win32Interop.MA_NOACTIVATE);
                }
                break;

            case Win32Interop.WM_SYSCOMMAND:
                int cmd = (int)(wParam.ToInt64() & 0xFFF0);
                if (cmd == Win32Interop.SC_MINIMIZE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
                break;

            case Win32Interop.WM_WINDOWPOSCHANGING:
                var pos = Marshal.PtrToStructure<Win32Interop.WINDOWPOS>(lParam);
                if ((pos.flags & Win32Interop.SWP_NOZORDER) == 0 && pos.hwndInsertAfter != Win32Interop.HWND_BOTTOM)
                {
                    pos.hwndInsertAfter = Win32Interop.HWND_BOTTOM;
                    Marshal.StructureToPtr(pos, lParam, false);
                }
                break;

            case Win32Interop.WM_WINDOWPOSCHANGED:
                if (!_isSyncingZOrder)
                {
                    _isSyncingZOrder = true;
                    try
                    {
                        _backdropLayer?.KeepDirectlyBehind(hwnd);
                    }
                    finally
                    {
                        _isSyncingZOrder = false;
                    }
                }
                break;

            case Win32Interop.WM_DISPLAYCHANGE:
                _monitorService.ScheduleRefresh();
                break;

            case Win32Interop.WM_SETTINGCHANGE:
                _themeService.RefreshSystemTheme();
                break;

            case Win32Interop.WM_DPICHANGED:
                Dispatcher.BeginInvoke(() =>
                {
                    NativeDesktopHelper.SetBoundsPhysical(
                        hwnd,
                        _monitor.WorkArea.Left,
                        _monitor.WorkArea.Top,
                        _monitor.WorkArea.Width,
                        _monitor.WorkArea.Height,
                        keepBottom: true);
                    _backdropLayer?.UpdateBoundsAndZOrder(_monitor.WorkArea, hwnd);
                });
                break;
        }

        return IntPtr.Zero;
    }
}
