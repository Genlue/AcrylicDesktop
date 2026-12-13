using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Native;

namespace AcrylicDesktop.Shell.Grid;

/// <summary>
/// Semi-transparent edit-mode grid overlay rendered per monitor with drop-target snap highlights.
/// </summary>
public partial class GridOverlayWindow : Window
{
    private MonitorInfoModel _monitor;
    private GridConfig _gridConfig;
    private HwndSource? _hwndSource;
    private Border? _highlightRect;
    private Border? _liveOutlineRect;

    public GridOverlayWindow(MonitorInfoModel monitor, GridConfig gridConfig)
    {
        _monitor = monitor;
        _gridConfig = gridConfig;

        InitializeComponent();
    }

    public void UpdateLayout(MonitorInfoModel monitor, GridConfig gridConfig)
    {
        _monitor = monitor;
        _gridConfig = gridConfig;
        PositionToWorkArea();
        RebuildGridVisuals();
    }

    public void ShowDropHighlight(int column, int row, int columnSpan, int rowSpan, PixelRect? liveOutlinePx = null)
    {
        if (_highlightRect == null) return;

        var cellRect = GridLayoutEngine.GetCellBoundsPhysical(_monitor, _gridConfig, column, row, columnSpan, rowSpan);
        double scale = _monitor.ScaleFactor;

        double relLeft = (cellRect.Left - _monitor.WorkArea.Left) / scale;
        double relTop = (cellRect.Top - _monitor.WorkArea.Top) / scale;
        double w = cellRect.Width / scale;
        double h = cellRect.Height / scale;

        Canvas.SetLeft(_highlightRect, relLeft);
        Canvas.SetTop(_highlightRect, relTop);
        _highlightRect.Width = Math.Max(8, w);
        _highlightRect.Height = Math.Max(8, h);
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
        if (_highlightRect != null)
        {
            _highlightRect.Visibility = Visibility.Collapsed;
        }
        if (_liveOutlineRect != null)
        {
            _liveOutlineRect.Visibility = Visibility.Collapsed;
        }
    }

    public void SendBelowWidgets()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: true);
        PositionToWorkArea();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        // Make click-through so mouse hits reach widgets and desktop directly
        long exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE).ToInt64();
        exStyle |= Win32Interop.WS_EX_TRANSPARENT | Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
        Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE, new IntPtr(exStyle));

        NativeDesktopHelper.AttachToDesktopLayer(hwnd, noActivate: true);
        PositionToWorkArea();
        RebuildGridVisuals();
    }

    protected override void OnClosed(EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        base.OnClosed(e);
    }

    private void PositionToWorkArea()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        NativeDesktopHelper.SetBoundsPhysical(
            hwnd,
            _monitor.WorkArea.Left,
            _monitor.WorkArea.Top,
            _monitor.WorkArea.Width,
            _monitor.WorkArea.Height,
            keepBottom: true);
    }

    private void RebuildGridVisuals()
    {
        GridCanvas.Children.Clear();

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
                    CornerRadius = new CornerRadius(4)
                };
                Canvas.SetLeft(cellBorder, (px.Left - _monitor.WorkArea.Left) / scale);
                Canvas.SetTop(cellBorder, (px.Top - _monitor.WorkArea.Top) / scale);
                GridCanvas.Children.Add(cellBorder);
            }
        }

        var highlightFill = Application.Current?.TryFindResource("GridHighlightFillBrush") as Brush
                            ?? new SolidColorBrush(Color.FromArgb(0x38, 0x60, 0xCD, 0xFF));
        var highlightStroke = Application.Current?.TryFindResource("GridHighlightBorderBrush") as Brush
                              ?? new SolidColorBrush(Color.FromArgb(0xCC, 0x60, 0xCD, 0xFF));

        _highlightRect = new Border
        {
            Background = highlightFill,
            BorderBrush = highlightStroke,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Visibility = Visibility.Collapsed
        };
        GridCanvas.Children.Add(_highlightRect);

        _liveOutlineRect = new Border
        {
            Background = highlightFill,
            BorderBrush = highlightStroke,
            BorderThickness = new Thickness(2),
            Opacity = 0.65,
            CornerRadius = new CornerRadius(8),
            Visibility = Visibility.Collapsed
        };
        GridCanvas.Children.Add(_liveOutlineRect);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32Interop.WM_MOUSEACTIVATE:
                handled = true;
                return new IntPtr(Win32Interop.MA_NOACTIVATE);

            case Win32Interop.WM_SYSCOMMAND:
                if ((int)(wParam.ToInt64() & 0xFFF0) == Win32Interop.SC_MINIMIZE)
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

            case Win32Interop.WM_DPICHANGED:
                Dispatcher.BeginInvoke(() =>
                {
                    PositionToWorkArea();
                    RebuildGridVisuals();
                });
                break;
        }

        return IntPtr.Zero;
    }
}
