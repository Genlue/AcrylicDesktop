using System.Runtime.InteropServices;
using System.Windows.Threading;
using AcrylicDesktop.Shell.Native;
using Microsoft.Win32;

namespace AcrylicDesktop.Shell.Core;

/// <summary>
/// Tracks active monitors, physical pixel bounds, PerMonitorV2 DPI factors, and hotplug/display changes.
/// </summary>
public sealed class MonitorService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _debounceTimer;
    private List<MonitorInfoModel> _monitors = [];
    private bool _disposed;

    public event EventHandler? MonitorsChanged;

    public IReadOnlyList<MonitorInfoModel> Monitors => _monitors;

    public MonitorService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _debounceTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            RefreshNow();
        };

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        RefreshNow();
    }

    public void RefreshNow()
    {
        _monitors = EnumerateMonitors();
        MonitorsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ScheduleRefresh()
    {
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    public MonitorInfoModel? GetMonitorAtCursor()
    {
        if (!Win32Interop.GetCursorPos(out var pt))
        {
            return _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors.FirstOrDefault();
        }

        return _monitors.FirstOrDefault(m =>
                   pt.X >= m.Bounds.Left && pt.X < m.Bounds.Right &&
                   pt.Y >= m.Bounds.Top && pt.Y < m.Bounds.Bottom)
               ?? _monitors.FirstOrDefault(m => m.IsPrimary)
               ?? _monitors.FirstOrDefault();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(ScheduleRefresh);
    }

    internal static List<MonitorInfoModel> EnumerateMonitors()
    {
        var results = new List<MonitorInfoModel>();
        var usedStableIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Win32Interop.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref Win32Interop.RECT _, IntPtr _) =>
        {
            var info = new Win32Interop.MONITORINFOEXW
            {
                cbSize = Marshal.SizeOf<Win32Interop.MONITORINFOEXW>()
            };

            if (!Win32Interop.GetMonitorInfoW(hMonitor, ref info))
            {
                return true;
            }

            uint dpiX = 96;
            uint dpiY = 96;
            if (Win32Interop.GetDpiForMonitor(hMonitor, Win32Interop.MDT_EFFECTIVE_DPI, out uint x, out uint y) == 0 && x > 0 && y > 0)
            {
                dpiX = x;
                dpiY = y;
            }

            string deviceName = info.szDevice ?? string.Empty;
            string friendlyName = deviceName;
            string stableId = deviceName;

            var dd = new Win32Interop.DISPLAY_DEVICEW
            {
                cb = Marshal.SizeOf<Win32Interop.DISPLAY_DEVICEW>()
            };

            if (Win32Interop.EnumDisplayDevicesW(deviceName, 0, ref dd, Win32Interop.EDD_GET_DEVICE_INTERFACE_NAME))
            {
                if (!string.IsNullOrWhiteSpace(dd.DeviceString))
                {
                    friendlyName = dd.DeviceString;
                }
                if (!string.IsNullOrWhiteSpace(dd.DeviceID))
                {
                    stableId = dd.DeviceID;
                }
            }

            if (string.IsNullOrWhiteSpace(stableId))
            {
                stableId = $"MONITOR_{results.Count + 1}";
            }

            string uniqueId = stableId;
            int suffix = 2;
            while (!usedStableIds.Add(uniqueId))
            {
                uniqueId = $"{stableId}#{suffix++}";
            }

            results.Add(new MonitorInfoModel
            {
                StableId = uniqueId,
                DeviceName = deviceName,
                FriendlyName = friendlyName,
                IsPrimary = (info.dwFlags & Win32Interop.MONITORINFOF_PRIMARY) != 0,
                Bounds = new PixelRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom),
                WorkArea = new PixelRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom),
                DpiX = dpiX,
                DpiY = dpiY
            });

            return true;
        }, IntPtr.Zero);

        results.Sort((a, b) =>
        {
            int primaryCmp = b.IsPrimary.CompareTo(a.IsPrimary);
            if (primaryCmp != 0) return primaryCmp;
            int xCmp = a.Bounds.Left.CompareTo(b.Bounds.Left);
            return xCmp != 0 ? xCmp : a.Bounds.Top.CompareTo(b.Bounds.Top);
        });

        return results;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }
}
