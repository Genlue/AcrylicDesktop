using System.Runtime.InteropServices;
using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Telemetry;

public sealed record SystemMonitorSnapshot(
    int CpuPercent,
    double MemoryUsedGb,
    double MemoryTotalGb,
    int MemoryPercent,
    bool HasBattery,
    int BatteryPercent,
    bool IsCharging,
    string UptimeText);

/// <summary>
/// Lightweight Win32 telemetry source (GetSystemTimes + GlobalMemoryStatusEx + GetSystemPowerStatus).
/// </summary>
public sealed class SystemMonitorDataSource : ObservableDataSource<SystemMonitorSnapshot>
{
    private Timer? _timer;
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasPrevCpu;

    public override string SourceId => "system-monitor";

    public SystemMonitorDataSource() : base(new SystemMonitorSnapshot(0, 0, 0, 0, false, 100, false, "0m"))
    {
    }

    public override void Start()
    {
        if (_timer != null) return;
        SampleNow();
        _timer = new Timer(_ => SampleNow(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public override void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public override void RefreshNow() => SampleNow();

    private void SampleNow()
    {
        int cpu = ReadCpuPercent();
        var (usedGb, totalGb, memPct) = ReadMemory();
        var (hasBat, batPct, charging) = ReadPower();

        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        string uptimeText = uptime.TotalDays >= 1
            ? $"{(int)uptime.TotalDays}天{uptime.Hours}时"
            : $"{uptime.Hours}时{uptime.Minutes}分";

        Publish(new SystemMonitorSnapshot(cpu, usedGb, totalGb, memPct, hasBat, batPct, charging, uptimeText));
    }

    private int ReadCpuPercent()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            return Current.CpuPercent;
        }

        ulong idle = ToUInt64(idleFt);
        ulong kernel = ToUInt64(kernelFt);
        ulong user = ToUInt64(userFt);

        if (!_hasPrevCpu)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasPrevCpu = true;
            return 0;
        }

        ulong dIdle = idle - _prevIdle;
        ulong dKernel = kernel - _prevKernel;
        ulong dUser = user - _prevUser;
        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong total = dKernel + dUser;
        if (total == 0) return Current.CpuPercent;

        double busy = (total - dIdle) / (double)total;
        return Math.Clamp((int)Math.Round(busy * 100.0), 0, 100);
    }

    private static (double UsedGb, double TotalGb, int Percent) ReadMemory()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
        {
            return (0, 0, 0);
        }

        const double gb = 1024.0 * 1024.0 * 1024.0;
        double total = mem.ullTotalPhys / gb;
        double used = (mem.ullTotalPhys - mem.ullAvailPhys) / gb;
        int pct = (int)Math.Clamp(mem.dwMemoryLoad, 0, 100);
        return (Math.Round(used, 1), Math.Round(total, 1), pct);
    }

    private static (bool HasBattery, int Percent, bool IsCharging) ReadPower()
    {
        if (!GetSystemPowerStatus(out var power))
        {
            return (false, 100, false);
        }

        bool noBattery = (power.BatteryFlag & 128) != 0 || power.BatteryLifePercent == 255;
        bool charging = power.ACLineStatus == 1;
        int pct = Math.Clamp((int)power.BatteryLifePercent, 0, 100);
        return (!noBattery, pct, charging);
    }

    private static ulong ToUInt64(FILETIME ft) => ((ulong)(uint)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);
}
