using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace AcrylicDesktop.Controls;

/// <summary>
/// Attaches Windows 11 Acrylic blur and 8px rounded corners to WPF ContextMenu and Popup windows.
/// </summary>
public static class AcrylicMenuBehavior
{
    public static readonly DependencyProperty EnableAcrylicProperty =
        DependencyProperty.RegisterAttached(
            "EnableAcrylic",
            typeof(bool),
            typeof(AcrylicMenuBehavior),
            new PropertyMetadata(false, OnEnableAcrylicChanged));

    public static bool GetEnableAcrylic(DependencyObject obj) => (bool)obj.GetValue(EnableAcrylicProperty);
    public static void SetEnableAcrylic(DependencyObject obj, bool value) => obj.SetValue(EnableAcrylicProperty, value);

    private static void OnEnableAcrylicChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ContextMenu menu)
        {
            if ((bool)e.NewValue)
            {
                menu.Opened += OnContextMenuOpened;
            }
            else
            {
                menu.Opened -= OnContextMenuOpened;
            }
        }
        else if (d is Popup popup)
        {
            if ((bool)e.NewValue)
            {
                popup.Opened += OnPopupOpened;
            }
            else
            {
                popup.Opened -= OnPopupOpened;
            }
        }
    }

    private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is Visual visual)
        {
            ApplyToVisualPopup(visual);
        }
    }

    private static void OnPopupOpened(object? sender, EventArgs e)
    {
        if (sender is Popup { Child: Visual child })
        {
            ApplyToVisualPopup(child);
        }
    }

    private static void ApplyToVisualPopup(Visual visual)
    {
        if (PresentationSource.FromVisual(visual) is not HwndSource source || source.Handle == IntPtr.Zero)
        {
            return;
        }

        IntPtr hwnd = source.Handle;
        bool isDark = ResolveCurrentIsDark();

        if (source.CompositionTarget != null)
        {
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        int darkMode = isDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));

        int corner = 2; // DWMWCP_ROUND (8px)
        DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));

        Color tint = isDark
            ? Color.FromArgb(0xB8, 0x22, 0x22, 0x28)
            : Color.FromArgb(0xBE, 0xFA, 0xFC, 0xFF);

        uint abgr = ((uint)tint.A << 24) | ((uint)tint.B << 16) | ((uint)tint.G << 8) | tint.R;
        var accent = new AccentPolicy
        {
            AccentState = 4, // ACCENT_ENABLE_ACRYLICBLURBEHIND
            AccentFlags = 2,
            GradientColor = abgr,
            AnimationId = 0
        };

        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = 19, // WCA_ACCENT_POLICY
                SizeOfData = size,
                Data = ptr
            };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static bool ResolveCurrentIsDark()
    {
        if (Application.Current?.TryFindResource("PrimaryTextBrush") is SolidColorBrush textBrush)
        {
            return textBrush.Color.R > 128;
        }
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
}
