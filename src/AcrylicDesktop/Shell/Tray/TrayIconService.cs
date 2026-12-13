using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AcrylicDesktop.Shell.Native;

namespace AcrylicDesktop.Shell.Tray;

/// <summary>
/// Manages the Windows system tray icon and slimmed-down Acrylic context menu.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const uint TrayIconId = 1001;
    private const int CallbackMessage = Win32Interop.WM_USER + 101;

    private readonly Func<bool> _isLockedProvider;
    private readonly HwndSource _messageWindow;
    private readonly uint _taskbarCreatedMsg;
    private IntPtr _hIcon;
    private ContextMenu? _contextMenu;
    private bool _isVisible;
    private bool _disposed;

    public bool IsVisible => _isVisible;

    public event EventHandler<bool>? LockModeToggleRequested;
    public event EventHandler? OpenSidebarRequested;
    public event EventHandler? OpenWidgetLibraryRequested;
    public event EventHandler? OpenSoftwareSettingsRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService(Func<bool> isLockedProvider, bool initiallyVisible = true)
    {
        _isLockedProvider = isLockedProvider;
        _taskbarCreatedMsg = Win32Interop.RegisterWindowMessageW("TaskbarCreated");

        var parameters = new HwndSourceParameters("AcrylicDesktopTrayMessageWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);

        _hIcon = CreateFluentTrayIcon();
        BuildContextMenu();

        if (initiallyVisible)
        {
            SetVisible(true);
        }
    }

    public void SetVisible(bool visible)
    {
        if (_disposed || _isVisible == visible) return;

        if (visible)
        {
            AddTrayIcon();
            _isVisible = true;
        }
        else
        {
            RemoveTrayIcon();
            _isVisible = false;
        }
    }

    private void AddTrayIcon()
    {
        var data = CreateNotifyIconData(Win32Interop.NIF_MESSAGE | Win32Interop.NIF_ICON | Win32Interop.NIF_TIP);
        Win32Interop.Shell_NotifyIconW(Win32Interop.NIM_ADD, ref data);
    }

    private void RemoveTrayIcon()
    {
        var data = CreateNotifyIconData(0);
        Win32Interop.Shell_NotifyIconW(Win32Interop.NIM_DELETE, ref data);
    }

    private Win32Interop.NOTIFYICONDATAW CreateNotifyIconData(uint flags)
    {
        return new Win32Interop.NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<Win32Interop.NOTIFYICONDATAW>(),
            hWnd = _messageWindow.Handle,
            uID = TrayIconId,
            uFlags = flags,
            uCallbackMessage = CallbackMessage,
            hIcon = _hIcon,
            szTip = "AcrylicDesktop 桌面小组件"
        };
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu
        {
            Style = Application.Current?.TryFindResource("FluentContextMenuStyle") as Style
        };

        var itemStyle = Application.Current?.TryFindResource("FluentMenuItemStyle") as Style;
        var sepStyle = Application.Current?.TryFindResource("FluentSeparatorStyle") as Style;

        menu.Items.Add(new MenuItem
        {
            Header = "AcrylicDesktop",
            IsEnabled = false,
            Style = itemStyle
        });

        menu.Items.Add(new Separator { Style = sepStyle });

        var sidebarItem = new MenuItem
        {
            Header = "打开侧边组件栏",
            Style = itemStyle
        };
        sidebarItem.Click += (_, _) => OpenSidebarRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(sidebarItem);

        var editModeItem = new MenuItem
        {
            Header = "编辑桌面布局",
            Style = itemStyle
        };
        editModeItem.Click += (_, _) => LockModeToggleRequested?.Invoke(this, !_isLockedProvider());
        menu.Items.Add(editModeItem);

        var libraryItem = new MenuItem
        {
            Header = "打开小组件库...",
            Style = itemStyle
        };
        libraryItem.Click += (_, _) => OpenWidgetLibraryRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(libraryItem);

        var settingsItem = new MenuItem
        {
            Header = "软件设置...",
            Style = itemStyle
        };
        settingsItem.Click += (_, _) => OpenSoftwareSettingsRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(settingsItem);

        menu.Items.Add(new Separator { Style = sepStyle });

        var exitItem = new MenuItem
        {
            Header = "退出",
            Style = itemStyle
        };
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(exitItem);

        menu.Opened += (_, _) =>
        {
            editModeItem.IsChecked = !_isLockedProvider();
        };

        _contextMenu = menu;
    }

    private void ShowContextMenu()
    {
        if (_contextMenu == null) return;

        Win32Interop.SetForegroundWindow(_messageWindow.Handle);
        _contextMenu.Placement = PlacementMode.MousePoint;
        _contextMenu.IsOpen = true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            if (_isVisible)
            {
                AddTrayIcon();
            }
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == CallbackMessage)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == Win32Interop.WM_RBUTTONUP || mouseMsg == Win32Interop.WM_LBUTTONUP)
            {
                ShowContextMenu();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private static IntPtr CreateFluentTrayIcon()
    {
        const int size = 32;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bgBrush = new LinearGradientBrush(
                Color.FromRgb(0x2B, 0x86, 0xDE),
                Color.FromRgb(0x60, 0xCD, 0xFF),
                new Point(0, 0),
                new Point(1, 1));
            dc.DrawRoundedRectangle(bgBrush, null, new Rect(2, 2, 28, 28), 6, 6);

            var cardBrush = new SolidColorBrush(Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF));
            dc.DrawRoundedRectangle(cardBrush, null, new Rect(7, 7, 8, 8), 2, 2);
            dc.DrawRoundedRectangle(cardBrush, null, new Rect(17, 7, 8, 8), 2, 2);
            dc.DrawRoundedRectangle(cardBrush, null, new Rect(7, 17, 18, 8), 2, 2);
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        byte[] pngBytes = ms.ToArray();

        return Win32Interop.CreateIconFromResourceEx(
            pngBytes,
            (uint)pngBytes.Length,
            fIcon: true,
            dwVer: 0x00030000,
            cxDesired: size,
            cyDesired: size,
            Flags: 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        RemoveTrayIcon();

        if (_hIcon != IntPtr.Zero)
        {
            Win32Interop.DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }

        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
