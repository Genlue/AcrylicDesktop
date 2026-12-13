using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Native;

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

/// <summary>
/// PerMonitorV2 desktop-anchored Acrylic host window that renders any Widget view and handles Edit Mode drag/resize.
/// </summary>
public partial class WidgetHostWindow : Window
{
    private readonly ThemeService _themeService;
    private readonly MonitorService _monitorService;
    private readonly bool _supportsCustomCity;
    private MonitorInfoModel _monitor;
    private PixelRect _targetPhysicalBounds;
    private HwndSource? _hwndSource;
    private bool _isLocked = true;

    private bool _isDragging;
    private bool _isResizing;
    private Win32Interop.POINT _dragStartCursorPx;
    private PixelRect _dragStartBoundsPx;
    private int _lastDragLeftPx;
    private int _lastDragTopPx;

    public string WidgetId { get; }
    public string MonitorStableId => _monitor.StableId;

    public event EventHandler<WidgetDragPreviewEventArgs>? DragPreviewRequested;
    public event EventHandler<WidgetResizePreviewEventArgs>? ResizePreviewRequested;
    public event EventHandler<string>? RemoveWidgetRequested;
    public event EventHandler<string>? ConfigureWidgetCityRequested;
    public event EventHandler<bool>? LockModeToggleRequested;
    public event EventHandler? OpenSidebarRequested;
    public event EventHandler<string>? OpenWidgetLibraryRequested;
    public event EventHandler? OpenSoftwareSettingsRequested;
    public event EventHandler? ExitRequested;

    public WidgetHostWindow(
        string widgetId,
        MonitorInfoModel monitor,
        FrameworkElement widgetView,
        ThemeService themeService,
        MonitorService monitorService,
        bool isLocked,
        bool supportsCustomCity)
    {
        WidgetId = widgetId;
        _monitor = monitor;
        _themeService = themeService;
        _monitorService = monitorService;
        _isLocked = isLocked;
        _supportsCustomCity = supportsCustomCity;

        InitializeComponent();
        WidgetContentHost.Content = widgetView;
        WidgetSettingsButton.Visibility = supportsCustomCity ? Visibility.Visible : Visibility.Collapsed;
        BuildContextMenu();
        ApplyLockState(isLocked);
    }

    public void SetLockState(bool isLocked)
    {
        if (_isLocked == isLocked) return;
        _isLocked = isLocked;
        ApplyLockState(isLocked);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: _isLocked);
        }
    }

    private void ApplyLockState(bool isLocked)
    {
        EditChrome.Visibility = isLocked ? Visibility.Collapsed : Visibility.Visible;
    }

    public void UpdateBounds(MonitorInfoModel monitor, PixelRect physicalBounds)
    {
        _monitor = monitor;
        _targetPhysicalBounds = physicalBounds;

        int radiusPx = Math.Max(4, (int)Math.Round(8 * monitor.ScaleFactor));
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeDesktopHelper.SetBoundsPhysical(
                hwnd,
                physicalBounds.Left,
                physicalBounds.Top,
                physicalBounds.Width,
                physicalBounds.Height,
                keepBottom: true,
                roundCornerRadiusPx: radiusPx);
        }
    }

    public void RefreshTheme()
    {
        NativeDesktopHelper.ApplyAcrylicLayeredEffect(
            this,
            _themeService.GetAcrylicTintColor());
    }

    public void EnsureDesktopLayer()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int radiusPx = Math.Max(4, (int)Math.Round(8 * _monitor.ScaleFactor));
        NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: _isLocked);
        NativeDesktopHelper.SetBoundsPhysical(
            hwnd,
            _targetPhysicalBounds.Left,
            _targetPhysicalBounds.Top,
            _targetPhysicalBounds.Width,
            _targetPhysicalBounds.Height,
            keepBottom: true,
            roundCornerRadiusPx: radiusPx);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: _isLocked);
        NativeDesktopHelper.ApplyAcrylicLayeredEffect(
            this,
            _themeService.GetAcrylicTintColor());

        if (_targetPhysicalBounds.Width > 0 && _targetPhysicalBounds.Height > 0)
        {
            int radiusPx = Math.Max(4, (int)Math.Round(8 * _monitor.ScaleFactor));
            NativeDesktopHelper.SetBoundsPhysical(
                hwnd,
                _targetPhysicalBounds.Left,
                _targetPhysicalBounds.Top,
                _targetPhysicalBounds.Width,
                _targetPhysicalBounds.Height,
                keepBottom: true,
                roundCornerRadiusPx: radiusPx);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        base.OnClosed(e);
    }

    private void OnDragAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_isLocked || e.ChangedButton != MouseButton.Left) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        _isDragging = true;
        _dragStartCursorPx = pt;
        _dragStartBoundsPx = _targetPhysicalBounds;
        _lastDragLeftPx = _targetPhysicalBounds.Left;
        _lastDragTopPx = _targetPhysicalBounds.Top;
        RootGrid.Opacity = 0.45;
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void OnDragAreaMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        int newLeft = _dragStartBoundsPx.Left + (pt.X - _dragStartCursorPx.X);
        int newTop = _dragStartBoundsPx.Top + (pt.Y - _dragStartCursorPx.Y);
        if (newLeft == _lastDragLeftPx && newTop == _lastDragTopPx) return;

        _lastDragLeftPx = newLeft;
        _lastDragTopPx = newTop;

        DragPreviewRequested?.Invoke(this, new WidgetDragPreviewEventArgs(
            WidgetId,
            _monitor.StableId,
            newLeft,
            newTop,
            _dragStartBoundsPx.Width,
            _dragStartBoundsPx.Height,
            IsCommit: false));
    }

    private void OnDragAreaMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        ((UIElement)sender).ReleaseMouseCapture();
        FinishDrag();
        e.Handled = true;
    }

    private void OnDragLostCapture(object sender, MouseEventArgs e)
    {
        if (_isDragging)
        {
            FinishDrag();
        }
    }

    private void FinishDrag()
    {
        _isDragging = false;
        RootGrid.Opacity = 1.0;

        if (!Win32Interop.GetCursorPos(out var pt))
        {
            pt = _dragStartCursorPx;
        }

        int newLeft = _dragStartBoundsPx.Left + (pt.X - _dragStartCursorPx.X);
        int newTop = _dragStartBoundsPx.Top + (pt.Y - _dragStartCursorPx.Y);

        DragPreviewRequested?.Invoke(this, new WidgetDragPreviewEventArgs(
            WidgetId,
            _monitor.StableId,
            newLeft,
            newTop,
            _dragStartBoundsPx.Width,
            _dragStartBoundsPx.Height,
            IsCommit: true));
    }

    private void OnResizeMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_isLocked || e.ChangedButton != MouseButton.Left) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        _isResizing = true;
        _dragStartCursorPx = pt;
        _dragStartBoundsPx = _targetPhysicalBounds;
        RootGrid.Opacity = 0.65;
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void OnResizeMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isResizing) return;
        if (!Win32Interop.GetCursorPos(out var pt)) return;

        int minSize = (int)Math.Round(100 * _monitor.ScaleFactor);
        int newWidth = Math.Max(minSize, _dragStartBoundsPx.Width + (pt.X - _dragStartCursorPx.X));
        int newHeight = Math.Max(minSize, _dragStartBoundsPx.Height + (pt.Y - _dragStartCursorPx.Y));

        ResizePreviewRequested?.Invoke(this, new WidgetResizePreviewEventArgs(
            WidgetId,
            _monitor.StableId,
            newWidth,
            newHeight,
            IsCommit: false));
    }

    private void OnResizeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isResizing) return;
        ((UIElement)sender).ReleaseMouseCapture();
        FinishResize();
        e.Handled = true;
    }

    private void OnResizeLostCapture(object sender, MouseEventArgs e)
    {
        if (_isResizing)
        {
            FinishResize();
        }
    }

    private void FinishResize()
    {
        _isResizing = false;
        RootGrid.Opacity = 1.0;

        if (!Win32Interop.GetCursorPos(out var pt))
        {
            pt = _dragStartCursorPx;
        }

        int minSize = (int)Math.Round(100 * _monitor.ScaleFactor);
        int newWidth = Math.Max(minSize, _dragStartBoundsPx.Width + (pt.X - _dragStartCursorPx.X));
        int newHeight = Math.Max(minSize, _dragStartBoundsPx.Height + (pt.Y - _dragStartCursorPx.Y));

        ResizePreviewRequested?.Invoke(this, new WidgetResizePreviewEventArgs(
            WidgetId,
            _monitor.StableId,
            newWidth,
            newHeight,
            IsCommit: true));
    }

    private void OnWidgetSettingsClick(object sender, RoutedEventArgs e)
    {
        ConfigureWidgetCityRequested?.Invoke(this, WidgetId);
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        RemoveWidgetRequested?.Invoke(this, WidgetId);
    }

    private void BuildContextMenu()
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

        if (_supportsCustomCity)
        {
            var cityItem = new MenuItem { Header = "设置独立城市...", Style = itemStyle };
            cityItem.Click += (_, _) => ConfigureWidgetCityRequested?.Invoke(this, WidgetId);
            menu.Items.Add(cityItem);
        }

        var settingsItem = new MenuItem { Header = "软件设置...", Style = itemStyle };
        settingsItem.Click += (_, _) => OpenSoftwareSettingsRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(settingsItem);

        menu.Items.Add(new Separator { Style = sepStyle });

        var removeItem = new MenuItem { Header = "移除此小组件", Style = itemStyle };
        removeItem.Click += (_, _) => RemoveWidgetRequested?.Invoke(this, WidgetId);
        menu.Items.Add(removeItem);

        var exitItem = new MenuItem { Header = "退出", Style = itemStyle };
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(exitItem);

        menu.Opened += (_, _) =>
        {
            editModeItem.IsChecked = !_isLocked;
        };

        RootGrid.ContextMenu = menu;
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
                if (!_isDragging && !_isResizing)
                {
                    var pos = Marshal.PtrToStructure<Win32Interop.WINDOWPOS>(lParam);
                    if ((pos.flags & Win32Interop.SWP_NOZORDER) == 0 && pos.hwndInsertAfter != Win32Interop.HWND_BOTTOM)
                    {
                        pos.hwndInsertAfter = Win32Interop.HWND_BOTTOM;
                        Marshal.StructureToPtr(pos, lParam, false);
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
                if (!_isDragging && !_isResizing)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_targetPhysicalBounds.Width > 0 && _targetPhysicalBounds.Height > 0)
                        {
                            int radiusPx = Math.Max(4, (int)Math.Round(8 * _monitor.ScaleFactor));
                            NativeDesktopHelper.SetBoundsPhysical(
                                hwnd,
                                _targetPhysicalBounds.Left,
                                _targetPhysicalBounds.Top,
                                _targetPhysicalBounds.Width,
                                _targetPhysicalBounds.Height,
                                keepBottom: true,
                                roundCornerRadiusPx: radiusPx);
                        }
                    });
                }
                break;
        }

        return IntPtr.Zero;
    }
}
