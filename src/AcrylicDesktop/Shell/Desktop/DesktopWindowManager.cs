using System.Windows;
using AcrylicDesktop.DataSources.Status;
using AcrylicDesktop.DataSources.Weather;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Grid;
using AcrylicDesktop.Shell.Native;
using AcrylicDesktop.Widgets.Abstractions;
using AcrylicDesktop.Widgets.Clock;
using AcrylicDesktop.Widgets.Weather;

namespace AcrylicDesktop.Shell.Desktop;

/// <summary>
/// Coordinates one flat DesktopCanvasWindow + Composition backdrop layer per monitor,
/// ensuring all widgets on a monitor sit on the exact same Z-order level with zero drop-shadow overlap.
/// </summary>
public sealed class DesktopWindowManager : IDisposable
{
    private readonly MonitorService _monitorService;
    private readonly ThemeService _themeService;
    private readonly SettingsService _settingsService;
    private readonly DesktopStatusDataSource _statusDataSource;
    private readonly WeatherDataSource _weatherDataSource;
    private readonly WidgetRegistry _widgetRegistry;
    private readonly WidgetDataProvider _dataProvider;

    private readonly Dictionary<string, DesktopCanvasWindow> _monitorHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string MonitorId, IWidgetDefinition Definition, FrameworkElement View)> _widgetViews = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public event EventHandler? ExitRequested;
    public event EventHandler? OpenSidebarRequested;
    public event EventHandler<string>? OpenWidgetLibraryRequested;
    public event EventHandler? OpenSoftwareSettingsRequested;
    public event EventHandler<bool>? LockStateChanged;
    public event EventHandler? LayoutsChanged;

    public bool IsLocked => _settingsService.Current.IsLocked;
    internal IReadOnlyCollection<DesktopCanvasWindow> ActiveWindows => _monitorHosts.Values;

    public DesktopWindowManager(
        MonitorService monitorService,
        ThemeService themeService,
        SettingsService settingsService,
        DesktopStatusDataSource statusDataSource,
        WeatherDataSource weatherDataSource,
        WidgetRegistry widgetRegistry,
        WidgetDataProvider dataProvider)
    {
        _monitorService = monitorService;
        _themeService = themeService;
        _settingsService = settingsService;
        _statusDataSource = statusDataSource;
        _weatherDataSource = weatherDataSource;
        _widgetRegistry = widgetRegistry;
        _dataProvider = dataProvider;

        _monitorService.MonitorsChanged += OnMonitorsChanged;
        _themeService.ThemeChanged += OnThemeChanged;
    }

    public void Initialize()
    {
        EnsureDefaultWidgetsSeeded();
        SyncAll();
    }

    public GridConfig GetMonitorGridConfig(string monitorStableId)
    {
        if (_settingsService.Current.MonitorLayouts.TryGetValue(monitorStableId, out var layout) &&
            layout.Grid != null)
        {
            return layout.Grid;
        }
        return _settingsService.Current.Grid;
    }

    public void SetLocked(bool isLocked)
    {
        if (_settingsService.Current.IsLocked == isLocked)
        {
            return;
        }

        _settingsService.Update(cfg => cfg.IsLocked = isLocked);
        PublishAllMonitorStatuses();
        SyncAll();
        LockStateChanged?.Invoke(this, isLocked);
    }

    public void ApplyMonitorGridConfig(string monitorStableId, int columns, int rows, int cellGap, int screenMargin)
    {
        var monitor = _monitorService.Monitors.FirstOrDefault(m =>
            string.Equals(m.StableId, monitorStableId, StringComparison.OrdinalIgnoreCase));

        _settingsService.Update(cfg =>
        {
            if (!cfg.MonitorLayouts.TryGetValue(monitorStableId, out var layout))
            {
                layout = new MonitorLayoutConfig { DeviceName = monitor?.DeviceName ?? string.Empty };
                cfg.MonitorLayouts[monitorStableId] = layout;
            }

            layout.Grid ??= cfg.Grid.Clone();
            layout.Grid.Columns = Math.Clamp(columns, 2, 32);
            layout.Grid.Rows = Math.Clamp(rows, 1, 24);
            layout.Grid.CellGap = Math.Clamp(cellGap, 0, 48);
            layout.Grid.ScreenMargin = Math.Clamp(screenMargin, 0, 96);

            int? effRows = monitor != null ? GridLayoutEngine.ComputeMetrics(monitor, layout.Grid).Rows : null;
            GridLayoutEngine.RealignWidgetsToGrid(layout.Grid, layout.Widgets, effRows);
        });

        SyncAll();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddWidget(string monitorStableId, string widgetType, int? columnSpan = null, int? rowSpan = null)
    {
        var def = _widgetRegistry.Get(widgetType);
        if (def == null) return;

        var monitor = _monitorService.Monitors.FirstOrDefault(m =>
                          string.Equals(m.StableId, monitorStableId, StringComparison.OrdinalIgnoreCase))
                      ?? _monitorService.Monitors.FirstOrDefault(m => m.IsPrimary)
                      ?? _monitorService.Monitors.FirstOrDefault();
        if (monitor == null) return;

        int desiredColSpan = Math.Max(1, columnSpan ?? def.DefaultColumnSpan);
        int desiredRowSpan = Math.Max(1, rowSpan ?? def.DefaultRowSpan);

        _settingsService.Update(cfg =>
        {
            if (!cfg.MonitorLayouts.TryGetValue(monitor.StableId, out var layout))
            {
                layout = new MonitorLayoutConfig { DeviceName = monitor.DeviceName, Grid = cfg.Grid.Clone() };
                cfg.MonitorLayouts[monitor.StableId] = layout;
            }

            var grid = layout.Grid ??= cfg.Grid.Clone();
            var metrics = GridLayoutEngine.ComputeMetrics(monitor, grid);

            var slot = GridLayoutEngine.FindNearestAvailableSlot(
                grid,
                desiredCol: Math.Max(0, metrics.Columns - desiredColSpan),
                desiredRow: 0,
                desiredColSpan: desiredColSpan,
                desiredRowSpan: desiredRowSpan,
                layout.Widgets,
                effectiveRowsOverride: metrics.Rows);

            layout.Widgets.Add(new WidgetPlacementConfig
            {
                Id = Guid.NewGuid().ToString("N"),
                WidgetType = widgetType,
                Column = slot.Column,
                Row = slot.Row,
                ColumnSpan = slot.ColumnSpan,
                RowSpan = slot.RowSpan
            });
        });

        SyncAll();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveWidget(string widgetId)
    {
        bool removed = false;
        _settingsService.Update(cfg =>
        {
            foreach (var layout in cfg.MonitorLayouts.Values)
            {
                int count = layout.Widgets.RemoveAll(w => string.Equals(w.Id, widgetId, StringComparison.OrdinalIgnoreCase));
                if (count > 0) removed = true;
            }
        });

        if (removed)
        {
            SyncAll();
            LayoutsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RealignMonitor(string? monitorStableId = null)
    {
        _monitorService.RefreshNow();
        _settingsService.Update(cfg =>
        {
            foreach (var mon in _monitorService.Monitors)
            {
                if (monitorStableId != null && !string.Equals(mon.StableId, monitorStableId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (cfg.MonitorLayouts.TryGetValue(mon.StableId, out var layout))
                {
                    var grid = layout.Grid ??= cfg.Grid.Clone();
                    int effRows = GridLayoutEngine.ComputeMetrics(mon, grid).Rows;
                    GridLayoutEngine.RealignWidgetsToGrid(grid, layout.Widgets, effRows);
                }
            }
        });

        SyncAll();
        foreach (var host in _monitorHosts.Values)
        {
            host.EnsureDesktopLayer();
        }
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EnsureDefaultWidgetsSeeded()
    {
        var primary = _monitorService.Monitors.FirstOrDefault(m => m.IsPrimary)
                      ?? _monitorService.Monitors.FirstOrDefault();
        if (primary == null) return;

        bool hasAnyWidgets = _settingsService.Current.MonitorLayouts.Values.Any(l => l.Widgets.Count > 0);
        if (hasAnyWidgets) return;

        _settingsService.Update(cfg =>
        {
            if (!cfg.MonitorLayouts.TryGetValue(primary.StableId, out var layout))
            {
                layout = new MonitorLayoutConfig { DeviceName = primary.DeviceName, Grid = cfg.Grid.Clone() };
                cfg.MonitorLayouts[primary.StableId] = layout;
            }

            var grid = layout.Grid ??= cfg.Grid.Clone();
            int defaultCol = Math.Max(0, grid.Columns - 2);
            layout.Widgets.Add(new WidgetPlacementConfig
            {
                Id = Guid.NewGuid().ToString("N"),
                WidgetType = ClockWidgetDefinition.TypeKey,
                Column = defaultCol,
                Row = 0,
                ColumnSpan = 2,
                RowSpan = 1
            });
            layout.Widgets.Add(new WidgetPlacementConfig
            {
                Id = Guid.NewGuid().ToString("N"),
                WidgetType = WeatherWidgetDefinition.TypeKey,
                Column = defaultCol,
                Row = 1,
                ColumnSpan = 2,
                RowSpan = 1
            });
        });
    }

    private void OnMonitorsChanged(object? sender, EventArgs e) => SyncAll();

    private void OnThemeChanged(object? sender, bool isDark)
    {
        PublishAllMonitorStatuses();
        foreach (var host in _monitorHosts.Values)
        {
            host.RefreshTheme();
        }
    }

    private void SyncAll()
    {
        var activeMonitors = _monitorService.Monitors;
        var activeMonitorIds = new HashSet<string>(activeMonitors.Select(m => m.StableId), StringComparer.OrdinalIgnoreCase);

        foreach (var staleMonId in _monitorHosts.Keys.Where(id => !activeMonitorIds.Contains(id)).ToList())
        {
            if (_monitorHosts.Remove(staleMonId, out var staleHost))
            {
                staleHost.Close();
            }
        }

        foreach (var monitor in activeMonitors)
        {
            EnsureMonitorConfigEntry(monitor);
        }

        PublishAllMonitorStatuses();

        var desiredWidgetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var monitor in activeMonitors)
        {
            if (!_settingsService.Current.MonitorLayouts.TryGetValue(monitor.StableId, out var layout))
            {
                continue;
            }

            var grid = layout.Grid ?? _settingsService.Current.Grid;
            var hostedList = new List<HostedMonitorWidget>(layout.Widgets.Count);

            foreach (var placement in layout.Widgets)
            {
                var def = _widgetRegistry.Get(placement.WidgetType);
                if (def == null) continue;

                desiredWidgetIds.Add(placement.Id);
                if (!_widgetViews.TryGetValue(placement.Id, out var cached) ||
                    !string.Equals(cached.MonitorId, monitor.StableId, StringComparison.OrdinalIgnoreCase))
                {
                    var view = def.CreateView(new WidgetContext(monitor.StableId, placement.Id, placement.CustomCity, _dataProvider));
                    cached = (monitor.StableId, def, view);
                    _widgetViews[placement.Id] = cached;
                }

                hostedList.Add(new HostedMonitorWidget(placement, cached.Definition, cached.View));
            }

            if (!_monitorHosts.TryGetValue(monitor.StableId, out var host))
            {
                host = CreateMonitorHost(monitor, grid);
                _monitorHosts[monitor.StableId] = host;
                host.SyncMonitorLayout(monitor, grid, _settingsService.Current.IsLocked, hostedList);
                host.Show();
            }
            else
            {
                host.SyncMonitorLayout(monitor, grid, _settingsService.Current.IsLocked, hostedList);
            }
        }

        foreach (string staleWidgetId in _widgetViews.Keys.Where(id => !desiredWidgetIds.Contains(id)).ToList())
        {
            _widgetViews.Remove(staleWidgetId);
        }
    }

    private DesktopCanvasWindow CreateMonitorHost(MonitorInfoModel monitor, GridConfig grid)
    {
        var host = new DesktopCanvasWindow(
            monitor,
            grid,
            _settingsService.Current.IsLocked,
            _themeService,
            _monitorService);

        host.DragPreviewRequested += OnWidgetDragPreview;
        host.ResizePreviewRequested += OnWidgetResizePreview;
        host.RemoveWidgetRequested += (_, id) => RemoveWidget(id);
        host.ConfigureWidgetCityRequested += (_, args) => ConfigureWidgetCity(args.WidgetId, args.View);
        host.LockModeToggleRequested += (_, nextLocked) => SetLocked(nextLocked);
        host.OpenSidebarRequested += (_, _) => OpenSidebarRequested?.Invoke(this, EventArgs.Empty);
        host.OpenWidgetLibraryRequested += (_, monId) => OpenWidgetLibraryRequested?.Invoke(this, monId);
        host.OpenSoftwareSettingsRequested += (_, _) => OpenSoftwareSettingsRequested?.Invoke(this, EventArgs.Empty);
        host.ExitRequested += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        return host;
    }

    private void OnWidgetDragPreview(object? sender, WidgetDragPreviewEventArgs e)
    {
        var placement = FindPlacement(e.WidgetId, out var sourceMonitorId);
        if (placement == null) return;

        var targetMonitor = _monitorService.GetMonitorAtCursor()
                            ?? _monitorService.Monitors.FirstOrDefault(m => string.Equals(m.StableId, sourceMonitorId, StringComparison.OrdinalIgnoreCase))
                            ?? _monitorService.Monitors.FirstOrDefault();
        if (targetMonitor == null) return;

        var grid = GetMonitorGridConfig(targetMonitor.StableId);
        var metrics = GridLayoutEngine.ComputeMetrics(targetMonitor, grid);

        var targetSpanSize = GridLayoutEngine.GetCellBoundsPhysical(
            targetMonitor,
            grid,
            0,
            0,
            placement.ColumnSpan,
            placement.RowSpan);

        int snapLeftPx = e.ProposedLeftPx;
        int snapTopPx = e.ProposedTopPx;
        bool hasCursor = Win32Interop.GetCursorPos(out var cursorPt);

        if (!string.Equals(sourceMonitorId, targetMonitor.StableId, StringComparison.OrdinalIgnoreCase) && hasCursor)
        {
            snapLeftPx = cursorPt.X - targetSpanSize.Width / 2;
            snapTopPx = cursorPt.Y - targetSpanSize.Height / 2;
        }

        var (snapCol, snapRow) = GridLayoutEngine.SnapDragToGrid(
            targetMonitor,
            grid,
            snapLeftPx,
            snapTopPx,
            placement.ColumnSpan,
            placement.RowSpan);

        var targetWidgets = _settingsService.Current.MonitorLayouts.TryGetValue(targetMonitor.StableId, out var targetLayout)
            ? targetLayout.Widgets
            : [];

        var resolved = GridLayoutEngine.FindNearestAvailableSlot(
            grid,
            snapCol,
            snapRow,
            placement.ColumnSpan,
            placement.RowSpan,
            targetWidgets,
            excludeWidgetId: e.WidgetId,
            effectiveRowsOverride: metrics.Rows);

        if (!e.IsCommit)
        {
            int ghostLeft = hasCursor ? cursorPt.X - targetSpanSize.Width / 2 : snapLeftPx;
            int ghostTop = hasCursor ? cursorPt.Y - targetSpanSize.Height / 2 : snapTopPx;

            var dragGhost = new PixelRect(
                ghostLeft,
                ghostTop,
                ghostLeft + targetSpanSize.Width,
                ghostTop + targetSpanSize.Height);

            foreach (var kv in _monitorHosts)
            {
                if (string.Equals(kv.Key, targetMonitor.StableId, StringComparison.OrdinalIgnoreCase))
                {
                    kv.Value.ShowDropHighlight(resolved.Column, resolved.Row, resolved.ColumnSpan, resolved.RowSpan, dragGhost);
                }
                else
                {
                    kv.Value.HideDropHighlight();
                }
            }
            return;
        }

        foreach (var host in _monitorHosts.Values)
        {
            host.HideDropHighlight();
        }

        _settingsService.Update(cfg =>
        {
            if (!string.Equals(sourceMonitorId, targetMonitor.StableId, StringComparison.OrdinalIgnoreCase))
            {
                if (sourceMonitorId != null && cfg.MonitorLayouts.TryGetValue(sourceMonitorId, out var oldLayout))
                {
                    oldLayout.Widgets.RemoveAll(w => string.Equals(w.Id, e.WidgetId, StringComparison.OrdinalIgnoreCase));
                }

                if (!cfg.MonitorLayouts.TryGetValue(targetMonitor.StableId, out var newLayout))
                {
                    newLayout = new MonitorLayoutConfig { DeviceName = targetMonitor.DeviceName, Grid = cfg.Grid.Clone() };
                    cfg.MonitorLayouts[targetMonitor.StableId] = newLayout;
                }

                placement.Column = resolved.Column;
                placement.Row = resolved.Row;
                placement.ColumnSpan = resolved.ColumnSpan;
                placement.RowSpan = resolved.RowSpan;
                newLayout.Widgets.Add(placement);
            }
            else
            {
                placement.Column = resolved.Column;
                placement.Row = resolved.Row;
                placement.ColumnSpan = resolved.ColumnSpan;
                placement.RowSpan = resolved.RowSpan;
            }
        });

        SyncAll();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnWidgetResizePreview(object? sender, WidgetResizePreviewEventArgs e)
    {
        var placement = FindPlacement(e.WidgetId, out var monitorId);
        if (placement == null || monitorId == null) return;

        var monitor = _monitorService.Monitors.FirstOrDefault(m =>
            string.Equals(m.StableId, monitorId, StringComparison.OrdinalIgnoreCase));
        if (monitor == null) return;

        var grid = GetMonitorGridConfig(monitor.StableId);
        var (spanC, spanR) = GridLayoutEngine.SnapResizeToGrid(
            monitor,
            grid,
            placement.Column,
            placement.Row,
            e.ProposedWidthPx,
            e.ProposedHeightPx);

        var widgets = _settingsService.Current.MonitorLayouts[monitor.StableId].Widgets;

        while ((spanC > 1 || spanR > 1) &&
               GridLayoutEngine.HasOverlap(placement.Column, placement.Row, spanC, spanR, widgets, e.WidgetId))
        {
            if (spanC >= spanR && spanC > 1) spanC--;
            else if (spanR > 1) spanR--;
            else break;
        }

        if (GridLayoutEngine.HasOverlap(placement.Column, placement.Row, spanC, spanR, widgets, e.WidgetId))
        {
            spanC = placement.ColumnSpan;
            spanR = placement.RowSpan;
        }

        if (!e.IsCommit)
        {
            var anchorCell = GridLayoutEngine.GetCellBoundsPhysical(monitor, grid, placement.Column, placement.Row, 1, 1);
            var outline = new PixelRect(
                anchorCell.Left,
                anchorCell.Top,
                anchorCell.Left + e.ProposedWidthPx,
                anchorCell.Top + e.ProposedHeightPx);

            if (_monitorHosts.TryGetValue(monitor.StableId, out var host))
            {
                host.ShowDropHighlight(placement.Column, placement.Row, spanC, spanR, outline);
            }
            return;
        }

        if (_monitorHosts.TryGetValue(monitor.StableId, out var hostToHide))
        {
            hostToHide.HideDropHighlight();
        }

        _settingsService.Update(_ =>
        {
            placement.ColumnSpan = spanC;
            placement.RowSpan = spanR;
        });

        SyncAll();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ConfigureWidgetCity(string widgetId, FrameworkElement widgetView)
    {
        var placement = FindPlacement(widgetId, out _);
        if (placement == null) return;

        var dialog = new AcrylicDesktop.Shell.Settings.WidgetCityDialog(_themeService, placement.CustomCity);
        dialog.ShowDialog();
        if (!dialog.WasAccepted) return;

        string? nextCity = dialog.ResultCity;
        _settingsService.Update(_ => placement.CustomCity = nextCity);

        if (widgetView is WeatherWidget weatherWidget)
        {
            weatherWidget.UpdateCustomCity(nextCity);
        }
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private WidgetPlacementConfig? FindPlacement(string widgetId, out string? monitorId)
    {
        foreach (var kv in _settingsService.Current.MonitorLayouts)
        {
            var found = kv.Value.Widgets.FirstOrDefault(w => string.Equals(w.Id, widgetId, StringComparison.OrdinalIgnoreCase));
            if (found != null)
            {
                monitorId = kv.Key;
                return found;
            }
        }
        monitorId = null;
        return null;
    }

    private void PublishAllMonitorStatuses()
    {
        string themeLabel = _themeService.GetThemeDisplayLabel();
        bool isLocked = _settingsService.Current.IsLocked;

        foreach (var monitor in _monitorService.Monitors)
        {
            _statusDataSource.UpdateMonitorStatus(
                monitor.StableId,
                new DesktopStatusSnapshot(
                    monitor.FriendlyName,
                    monitor.Bounds.Width,
                    monitor.Bounds.Height,
                    monitor.ScalePercent,
                    monitor.IsPrimary,
                    themeLabel,
                    isLocked));
        }
    }

    private void EnsureMonitorConfigEntry(MonitorInfoModel monitor)
    {
        if (!_settingsService.Current.MonitorLayouts.TryGetValue(monitor.StableId, out var existing))
        {
            _settingsService.Update(cfg =>
            {
                if (!cfg.MonitorLayouts.ContainsKey(monitor.StableId))
                {
                    cfg.MonitorLayouts[monitor.StableId] = new MonitorLayoutConfig
                    {
                        DeviceName = monitor.DeviceName,
                        Grid = cfg.Grid.Clone()
                    };
                }
            });
        }
        else if (existing.Grid == null)
        {
            _settingsService.Update(cfg =>
            {
                if (cfg.MonitorLayouts.TryGetValue(monitor.StableId, out var lay) && lay.Grid == null)
                {
                    lay.Grid = cfg.Grid.Clone();
                }
            });
        }
    }

    internal static PixelRect ComputeDefaultCardBounds(MonitorInfoModel monitor)
    {
        return GridLayoutEngine.GetCellBoundsPhysical(monitor, new GridConfig(), 10, 0, 2, 1);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _monitorService.MonitorsChanged -= OnMonitorsChanged;
        _themeService.ThemeChanged -= OnThemeChanged;

        foreach (var host in _monitorHosts.Values.ToList())
        {
            host.Close();
        }
        _monitorHosts.Clear();
        _widgetViews.Clear();
    }
}
