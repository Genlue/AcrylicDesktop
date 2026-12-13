using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AcrylicDesktop.Shell.Native;

/// <summary>
/// Helpers for desktop Z-order anchoring (anti Win+D), PerMonitorV2 positioning, and Windows 11 Acrylic backdrop.
/// </summary>
internal static class NativeDesktopHelper
{
    public static IntPtr GetDesktopHostHwnd()
    {
        IntPtr progman = Win32Interop.FindWindowW("Progman", null);
        if (progman != IntPtr.Zero)
        {
            IntPtr defView = Win32Interop.FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                return progman;
            }
        }

        IntPtr workerHost = IntPtr.Zero;
        Win32Interop.EnumWindows((hwnd, _) =>
        {
            IntPtr defView = Win32Interop.FindWindowExW(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                workerHost = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (workerHost != IntPtr.Zero)
        {
            return workerHost;
        }

        return progman != IntPtr.Zero ? progman : Win32Interop.GetShellWindow();
    }

    public static void AttachToDesktopLayer(IntPtr hwnd, bool noActivate)
    {
        if (hwnd == IntPtr.Zero) return;

        long exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE).ToInt64();
        exStyle |= Win32Interop.WS_EX_TOOLWINDOW;
        exStyle &= ~0x00040000L; // WS_EX_APPWINDOW
        if (noActivate)
        {
            exStyle |= Win32Interop.WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle &= ~Win32Interop.WS_EX_NOACTIVATE;
        }
        Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE, new IntPtr(exStyle));

        IntPtr desktopHost = GetDesktopHostHwnd();
        if (desktopHost != IntPtr.Zero)
        {
            Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWLP_HWNDPARENT, desktopHost);
        }

        Win32Interop.SetWindowPos(
            hwnd,
            Win32Interop.HWND_BOTTOM,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_FRAMECHANGED);
    }

    public static void SetBoundsPhysical(IntPtr hwnd, int x, int y, int width, int height, bool keepBottom = true)
    {
        if (hwnd == IntPtr.Zero) return;
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        uint flags = Win32Interop.SWP_NOACTIVATE;
        if (!keepBottom)
        {
            flags |= Win32Interop.SWP_NOZORDER;
        }

        Win32Interop.SetWindowPos(
            hwnd,
            keepBottom ? Win32Interop.HWND_BOTTOM : IntPtr.Zero,
            x, y, w, h,
            flags);
    }

    public static void ApplyAcrylicLayeredEffect(Window window, bool isDark, Color acrylicTint, int cornerPreference = Win32Interop.DWMWCP_ROUND)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var hwndSource = HwndSource.FromHwnd(hwnd);
        if (hwndSource?.CompositionTarget != null)
        {
            hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        // Disable NC drop shadow while preserving smooth anti-aliased DWM 8px rounded corners
        int ncrp = Win32Interop.DWMNCRP_DISABLED;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int));

        int darkMode = isDark ? 1 : 0;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int corner = cornerPreference;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        uint abgr = ((uint)acrylicTint.A << 24)
                  | ((uint)acrylicTint.B << 16)
                  | ((uint)acrylicTint.G << 8)
                  | acrylicTint.R;

        var accent = new Win32Interop.AccentPolicy
        {
            AccentState = Win32Interop.ACCENT_ENABLE_ACRYLICBLURBEHIND,
            AccentFlags = 2,
            GradientColor = abgr,
            AnimationId = 0
        };

        int accentSize = Marshal.SizeOf(accent);
        IntPtr accentPtr = Marshal.AllocHGlobal(accentSize);
        try
        {
            Marshal.StructureToPtr(accent, accentPtr, false);
            var data = new Win32Interop.WindowCompositionAttributeData
            {
                Attribute = Win32Interop.WCA_ACCENT_POLICY,
                SizeOfData = accentSize,
                Data = accentPtr
            };
            Win32Interop.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(accentPtr);
        }
    }

    public static void ApplyAcrylicEffect(
        Window window,
        bool isDark,
        Color acrylicTint,
        int cornerPreference = Win32Interop.DWMWCP_ROUND)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var hwndSource = HwndSource.FromHwnd(hwnd);
        if (hwndSource?.CompositionTarget != null)
        {
            hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        var margins = new Win32Interop.MARGINS
        {
            cxLeftWidth = -1,
            cxRightWidth = -1,
            cyTopHeight = -1,
            cyBottomHeight = -1
        };
        Win32Interop.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        int darkMode = isDark ? 1 : 0;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int corner = cornerPreference;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        int borderColor = isDark
            ? unchecked((int)0x00444448)
            : unchecked((int)0x00D4D4D8);
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

        uint abgr = ((uint)acrylicTint.A << 24)
                  | ((uint)acrylicTint.B << 16)
                  | ((uint)acrylicTint.G << 8)
                  | acrylicTint.R;

        var accent = new Win32Interop.AccentPolicy
        {
            AccentState = Win32Interop.ACCENT_ENABLE_ACRYLICBLURBEHIND,
            AccentFlags = 2,
            GradientColor = abgr,
            AnimationId = 0
        };

        int accentSize = Marshal.SizeOf(accent);
        IntPtr accentPtr = Marshal.AllocHGlobal(accentSize);
        try
        {
            Marshal.StructureToPtr(accent, accentPtr, false);
            var data = new Win32Interop.WindowCompositionAttributeData
            {
                Attribute = Win32Interop.WCA_ACCENT_POLICY,
                SizeOfData = accentSize,
                Data = accentPtr
            };
            Win32Interop.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(accentPtr);
        }
    }
}
