using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Native;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using CompositionContainerVisual = Windows.UI.Composition.ContainerVisual;

namespace AcrylicDesktop.Shell.Desktop;

/// <summary>
/// Manages the shared UI-thread Windows.UI.Composition Compositor and DispatcherQueue
/// for rendering zero-shadow, rounded-corner Acrylic backdrop cards per monitor.
/// </summary>
internal static class DesktopCompositionContext
{
    private static IntPtr _dispatcherQueueController;
    private static Compositor? _compositor;

    public static Compositor EnsureCompositor()
    {
        if (_dispatcherQueueController == IntPtr.Zero)
        {
            var options = new Win32Interop.DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf<Win32Interop.DispatcherQueueOptions>(),
                threadType = 2,    // DQTYPE_THREAD_CURRENT
                apartmentType = 2  // DQTAT_COM_STA
            };
            _ = Win32Interop.CreateDispatcherQueueController(options, out _dispatcherQueueController);
        }

        _compositor ??= new Compositor();
        return _compositor;
    }
}

/// <summary>
/// Single click-through Win32 visual window (WS_EX_NOREDIRECTIONBITMAP) per monitor that draws
/// flat, 8px-rounded Windows 11 HostBackdrop Acrylic regions directly behind DesktopCanvasWindow
/// with zero DWM drop shadows.
/// </summary>
internal sealed class DesktopBackdropLayer : IDisposable
{
    private delegate int CreateDesktopWindowTargetDelegate(
        IntPtr thisPtr,
        IntPtr hwndTarget,
        [MarshalAs(UnmanagedType.Bool)] bool isTopmost,
        out IntPtr result);

    private static readonly Guid IidCompositorDesktopInterop = new("29E691FA-4567-4DCA-B319-D0F207EB6807");

    private readonly IntPtr _hwnd;
    private readonly Compositor _compositor;
    private readonly DesktopWindowTarget? _target;
    private readonly CompositionContainerVisual _root;
    private readonly CompositionBackdropBrush _backdropBrush;
    private bool _disposed;

    public IntPtr Handle => _hwnd;

    public DesktopBackdropLayer(PixelRect workArea)
    {
        _compositor = DesktopCompositionContext.EnsureCompositor();
        _backdropBrush = _compositor.CreateHostBackdropBrush();
        _root = _compositor.CreateContainerVisual();

        uint exStyle = Win32Interop.WS_EX_NOREDIRECTIONBITMAP
                     | Win32Interop.WS_EX_TRANSPARENT
                     | Win32Interop.WS_EX_TOOLWINDOW
                     | Win32Interop.WS_EX_NOACTIVATE;
        uint style = Win32Interop.WS_POPUP | Win32Interop.WS_VISIBLE;

        _hwnd = Win32Interop.CreateWindowExW(
            exStyle,
            "Static",
            string.Empty,
            style,
            workArea.Left,
            workArea.Top,
            Math.Max(1, workArea.Width),
            Math.Max(1, workArea.Height),
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero) return;

        IntPtr desktopHost = NativeDesktopHelper.GetDesktopHostHwnd();
        if (desktopHost != IntPtr.Zero)
        {
            Win32Interop.SetWindowLongPtr(_hwnd, Win32Interop.GWLP_HWNDPARENT, desktopHost);
        }

        var margins = new Win32Interop.MARGINS
        {
            cxLeftWidth = -1,
            cxRightWidth = -1,
            cyTopHeight = -1,
            cyBottomHeight = -1
        };
        Win32Interop.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

        int useHost = 1;
        Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_USE_HOSTBACKDROPBRUSH, ref useHost, sizeof(int));

        int ncrp = Win32Interop.DWMNCRP_DISABLED;
        Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int));

        int corner = Win32Interop.DWMWCP_DONOTROUND;
        Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        Win32Interop.SetWindowPos(
            _hwnd,
            Win32Interop.HWND_BOTTOM,
            workArea.Left,
            workArea.Top,
            Math.Max(1, workArea.Width),
            Math.Max(1, workArea.Height),
            Win32Interop.SWP_NOACTIVATE);

        _target = CreateDesktopTarget(_compositor, _hwnd);
        if (_target != null)
        {
            _target.Root = _root;
        }
    }

    public void UpdateBoundsAndZOrder(PixelRect workArea, IntPtr canvasHwnd)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;

        IntPtr insertAfter = canvasHwnd != IntPtr.Zero ? canvasHwnd : Win32Interop.HWND_BOTTOM;
        Win32Interop.SetWindowPos(
            _hwnd,
            insertAfter,
            workArea.Left,
            workArea.Top,
            Math.Max(1, workArea.Width),
            Math.Max(1, workArea.Height),
            Win32Interop.SWP_NOACTIVATE);
    }

    public void KeepDirectlyBehind(IntPtr canvasHwnd)
    {
        if (_disposed || _hwnd == IntPtr.Zero || canvasHwnd == IntPtr.Zero) return;

        Win32Interop.SetWindowPos(
            _hwnd,
            canvasHwnd,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
    }

    public void UpdateCards(IReadOnlyList<PixelRect> relativeBoundsPx, double scaleFactor, Color tintColor)
    {
        if (_disposed) return;

        _root.Children.RemoveAll();
        if (relativeBoundsPx.Count == 0) return;

        float radius = (float)(8.0 * Math.Max(1.0, scaleFactor));
        byte subtleAlpha = (byte)Math.Clamp((int)Math.Round(tintColor.A * 0.35), 8, 64);
        var tintBrush = _compositor.CreateColorBrush(
            Windows.UI.Color.FromArgb(subtleAlpha, tintColor.R, tintColor.G, tintColor.B));

        foreach (var rect in relativeBoundsPx)
        {
            if (rect.Width <= 0 || rect.Height <= 0) continue;

            var cardContainer = _compositor.CreateContainerVisual();
            cardContainer.Offset = new Vector3(rect.Left, rect.Top, 0f);
            cardContainer.Size = new Vector2(rect.Width, rect.Height);

            var geometry = _compositor.CreateRoundedRectangleGeometry();
            geometry.Size = cardContainer.Size;
            geometry.CornerRadius = new Vector2(radius, radius);
            cardContainer.Clip = _compositor.CreateGeometricClip(geometry);

            var backdropVisual = _compositor.CreateSpriteVisual();
            backdropVisual.Size = cardContainer.Size;
            backdropVisual.Brush = _backdropBrush;
            cardContainer.Children.InsertAtTop(backdropVisual);

            var tintVisual = _compositor.CreateSpriteVisual();
            tintVisual.Size = cardContainer.Size;
            tintVisual.Brush = tintBrush;
            cardContainer.Children.InsertAtTop(tintVisual);

            _root.Children.InsertAtTop(cardContainer);
        }
    }

    private static DesktopWindowTarget? CreateDesktopTarget(Compositor compositor, IntPtr hwnd)
    {
        var objRef = ((WinRT.IWinRTObject)compositor).NativeObject;
        var iid = IidCompositorDesktopInterop;
        int hr = Marshal.QueryInterface(objRef.ThisPtr, ref iid, out IntPtr interopPtr);
        if (hr != 0 || interopPtr == IntPtr.Zero) return null;

        try
        {
            IntPtr vtable = Marshal.ReadIntPtr(interopPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtable, 3 * IntPtr.Size);
            var createTarget = Marshal.GetDelegateForFunctionPointer<CreateDesktopWindowTargetDelegate>(fnPtr);
            hr = createTarget(interopPtr, hwnd, false, out IntPtr targetPtr);
            if (hr != 0 || targetPtr == IntPtr.Zero) return null;

            try
            {
                return WinRT.MarshalInspectable<DesktopWindowTarget>.FromAbi(targetPtr);
            }
            finally
            {
                Marshal.Release(targetPtr);
            }
        }
        finally
        {
            Marshal.Release(interopPtr);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _root.Children.RemoveAll();
        _target?.Dispose();
        _root.Dispose();
        _backdropBrush.Dispose();

        if (_hwnd != IntPtr.Zero)
        {
            Win32Interop.DestroyWindow(_hwnd);
        }
    }
}
