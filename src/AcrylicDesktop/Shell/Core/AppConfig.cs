using System.Text.Json.Serialization;

namespace AcrylicDesktop.Shell.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemePreference
{
    System,
    Light,
    Dark
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccentPreference
{
    System,
    Blue,
    Purple,
    Green,
    Orange,
    Rose
}

/// <summary>
/// Persisted application configuration stored as local JSON.
/// </summary>
public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    public AccentPreference Accent { get; set; } = AccentPreference.System;

    /// <summary>
    /// Adjustable Acrylic translucency (20 = ultra clear, 95 = nearly opaque).
    /// </summary>
    public int AcrylicOpacityPercent { get; set; } = 52;

    public bool IsLocked { get; set; } = true;

    public bool AutoStart { get; set; } = false;

    public bool HideTrayIcon { get; set; } = false;

    public GridConfig Grid { get; set; } = new();

    public WeatherConfig Weather { get; set; } = new();

    public SidebarConfig Sidebar { get; set; } = new();

    public Dictionary<string, MonitorLayoutConfig> MonitorLayouts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class GridConfig
{
    public int Columns { get; set; } = 12;
    public int Rows { get; set; } = 6;
    public int CellGap { get; set; } = 10;
    public int ScreenMargin { get; set; } = 16;

    public GridConfig Clone() => new()
    {
        Columns = Columns,
        Rows = Rows,
        CellGap = CellGap,
        ScreenMargin = ScreenMargin
    };
}

public sealed class WeatherConfig
{
    /// <summary>
    /// City search query or "auto" for automatic IP geolocation.
    /// </summary>
    public string CityQuery { get; set; } = "auto";
    public string ResolvedCityName { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int RefreshIntervalMinutes { get; set; } = 30;
}

public sealed class SidebarConfig
{
    public string Hotkey { get; set; } = "Alt+W";
    public int Width { get; set; } = 380;
    public int Columns { get; set; } = 2;
    public int CellGap { get; set; } = 10;
    public List<SidebarWidgetItemConfig> Widgets { get; set; } = [];

    /// <summary>
    /// Legacy v1 list kept for seamless migration of existing config.json files.
    /// </summary>
    public List<string>? EnabledWidgetTypes { get; set; }
}

public sealed class SidebarWidgetItemConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string WidgetType { get; set; } = string.Empty;
    public int Column { get; set; }
    public int Row { get; set; }
    public int ColumnSpan { get; set; } = 2;
    public int RowSpan { get; set; } = 1;
    public int HeightDip { get; set; } = 136;
    public string? CustomCity { get; set; }
}

public sealed class MonitorLayoutConfig
{
    public string DeviceName { get; set; } = string.Empty;
    public GridConfig? Grid { get; set; }
    public List<WidgetPlacementConfig> Widgets { get; set; } = [];
}

public sealed class WidgetPlacementConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string WidgetType { get; set; } = string.Empty;
    public int Column { get; set; }
    public int Row { get; set; }
    public int ColumnSpan { get; set; } = 2;
    public int RowSpan { get; set; } = 2;
    /// <summary>
    /// Optional per-widget city override (used by Weather widgets; null/empty uses global default city).
    /// </summary>
    public string? CustomCity { get; set; }
}
