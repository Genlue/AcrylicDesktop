using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Status;

public sealed record DesktopStatusSnapshot(
    string MonitorFriendlyName,
    int WidthPx,
    int HeightPx,
    int ScalePercent,
    bool IsPrimary,
    string ThemeLabel,
    bool IsLocked);

/// <summary>
/// Provides per-monitor desktop residency status snapshots without touching UI elements.
/// </summary>
public sealed class DesktopStatusDataSource : ObservableDataSource<IReadOnlyDictionary<string, DesktopStatusSnapshot>>
{
    private readonly Dictionary<string, DesktopStatusSnapshot> _byMonitor = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _mapSync = new();

    public override string SourceId => "desktop-status";

    public DesktopStatusDataSource()
        : base(new Dictionary<string, DesktopStatusSnapshot>(StringComparer.OrdinalIgnoreCase))
    {
    }

    public void UpdateMonitorStatus(string monitorId, DesktopStatusSnapshot snapshot)
    {
        Dictionary<string, DesktopStatusSnapshot> copy;
        lock (_mapSync)
        {
            _byMonitor[monitorId] = snapshot;
            copy = new Dictionary<string, DesktopStatusSnapshot>(_byMonitor, StringComparer.OrdinalIgnoreCase);
        }
        Publish(copy);
    }

    public DesktopStatusSnapshot? GetForMonitor(string monitorId)
    {
        lock (_mapSync)
        {
            return _byMonitor.TryGetValue(monitorId, out var snap) ? snap : null;
        }
    }
}
