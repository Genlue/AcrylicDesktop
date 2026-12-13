using System.Net.NetworkInformation;
using System.Net.Sockets;
using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Network;

public sealed record NetworkSnapshot(
    bool IsConnected,
    string InterfaceName,
    string LocalIp,
    double DownloadBytesPerSec,
    double UploadBytesPerSec,
    string DownloadText,
    string UploadText);

/// <summary>
/// Background network throughput &amp; local IP telemetry source with zero UI dependencies.
/// </summary>
public sealed class NetworkDataSource : ObservableDataSource<NetworkSnapshot>
{
    private Timer? _timer;
    private long _prevRxBytes;
    private long _prevTxBytes;
    private DateTime _prevSampleUtc;
    private bool _hasSample;

    public override string SourceId => "network";

    public NetworkDataSource()
        : base(new NetworkSnapshot(false, "检测中", "--", 0, 0, "0 KB/s", "0 KB/s"))
    {
    }

    public override void Start()
    {
        if (_timer != null) return;
        SampleNow();
        _timer = new Timer(_ => SampleNow(), null, 1500, 1500);
    }

    public override void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public override void RefreshNow() => SampleNow();

    private void SampleNow()
    {
        try
        {
            var activeNics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
                .ToList();

            long totalRx = 0;
            long totalTx = 0;
            string primaryName = "未连接";
            string primaryIp = "--";

            foreach (var nic in activeNics)
            {
                var stats = nic.GetIPStatistics();
                totalRx += stats.BytesReceived;
                totalTx += stats.BytesSent;

                if (primaryIp == "--")
                {
                    var ipProps = nic.GetIPProperties();
                    var ipv4 = ipProps.UnicastAddresses
                        .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork &&
                                             !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal));
                    if (ipv4 != null)
                    {
                        primaryName = nic.Name;
                        primaryIp = ipv4.Address.ToString();
                    }
                }
            }

            var nowUtc = DateTime.UtcNow;
            double dlRate = 0;
            double ulRate = 0;

            if (_hasSample)
            {
                double elapsedSec = Math.Max(0.2, (nowUtc - _prevSampleUtc).TotalSeconds);
                dlRate = Math.Max(0, (totalRx - _prevRxBytes) / elapsedSec);
                ulRate = Math.Max(0, (totalTx - _prevTxBytes) / elapsedSec);
            }

            _prevRxBytes = totalRx;
            _prevTxBytes = totalTx;
            _prevSampleUtc = nowUtc;
            _hasSample = true;

            Publish(new NetworkSnapshot(
                IsConnected: activeNics.Count > 0 && primaryIp != "--",
                InterfaceName: primaryName,
                LocalIp: primaryIp,
                DownloadBytesPerSec: dlRate,
                UploadBytesPerSec: ulRate,
                DownloadText: FormatRate(dlRate),
                UploadText: FormatRate(ulRate)));
        }
        catch
        {
            // Keep last valid snapshot if NIC enumeration throws transiently
        }
    }

    internal static string FormatRate(double bytesPerSec)
    {
        if (bytesPerSec >= 1024 * 1024)
        {
            return $"{bytesPerSec / (1024.0 * 1024.0):0.0} MB/s";
        }
        if (bytesPerSec >= 1024)
        {
            return $"{bytesPerSec / 1024.0:0.0} KB/s";
        }
        return $"{Math.Round(bytesPerSec):0} B/s";
    }
}
