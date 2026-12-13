using System.IO;
using System.Text.Json;

namespace AcrylicDesktop.Shell.Core;

/// <summary>
/// Persists application settings and layouts to a local JSON file.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _configPath;
    private readonly object _sync = new();

    public AppConfig Current { get; private set; }

    public string ConfigPath => _configPath;

    public bool IsFirstRun { get; private set; }

    public event EventHandler? ConfigChanged;

    public SettingsService(string? configPath = null)
    {
        _configPath = configPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AcrylicDesktop",
            "config.json");

        Current = LoadInternal();
    }

    public void Update(Action<AppConfig> mutator)
    {
        lock (_sync)
        {
            mutator(Current);
            SaveInternal(Current);
        }
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Save()
    {
        lock (_sync)
        {
            SaveInternal(Current);
        }
    }

    private AppConfig LoadInternal()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                string json = File.ReadAllText(_configPath);
                var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (parsed != null)
                {
                    MigrateSidebarWidgets(parsed);
                    return parsed;
                }
            }
        }
        catch
        {
            // Fall back to defaults if local JSON is unreadable or corrupted
        }

        var defaults = new AppConfig();
        IsFirstRun = true;
        MigrateSidebarWidgets(defaults);
        SaveInternal(defaults);
        return defaults;
    }

    private static void MigrateSidebarWidgets(AppConfig config)
    {
        config.Sidebar.Width = Math.Clamp(config.Sidebar.Width <= 0 ? 380 : config.Sidebar.Width, 360, 460);
        config.Sidebar.Columns = Math.Clamp(config.Sidebar.Columns <= 0 ? 2 : config.Sidebar.Columns, 2, 4);
        config.Sidebar.CellGap = Math.Clamp(config.Sidebar.CellGap < 0 ? 10 : config.Sidebar.CellGap, 0, 24);

        int cols = config.Sidebar.Columns;
        if (config.Sidebar.Widgets.Count == 0)
        {
            var legacy = config.Sidebar.EnabledWidgetTypes;
            var seed = legacy is { Count: > 0 } ? legacy : ["clock", "weather"];
            int row = 0;
            foreach (string typeKey in seed)
            {
                if (!string.IsNullOrWhiteSpace(typeKey))
                {
                    config.Sidebar.Widgets.Add(new SidebarWidgetItemConfig
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        WidgetType = typeKey,
                        Column = 0,
                        Row = row++,
                        ColumnSpan = Math.Min(2, cols),
                        RowSpan = 1,
                        HeightDip = 136
                    });
                }
            }
        }
        else
        {
            bool allAtOrigin = config.Sidebar.Widgets.Count > 1 &&
                               config.Sidebar.Widgets.All(w => w.Column == 0 && w.Row == 0);
            bool needsRealign = false;
            var seen = new List<SidebarWidgetItemConfig>(config.Sidebar.Widgets.Count);

            foreach (var w in config.Sidebar.Widgets)
            {
                if (allAtOrigin && w.HeightDip >= 185)
                {
                    w.RowSpan = 2;
                }

                w.ColumnSpan = Math.Clamp(w.ColumnSpan < 1 ? Math.Min(2, cols) : w.ColumnSpan, 1, cols);
                w.RowSpan = Math.Clamp(w.RowSpan < 1 ? 1 : w.RowSpan, 1, 6);

                if (w.Column < 0 || w.Row < 0 || w.Column + w.ColumnSpan > cols ||
                    Grid.GridLayoutEngine.HasSidebarOverlap(w.Column, w.Row, w.ColumnSpan, w.RowSpan, seen))
                {
                    needsRealign = true;
                }
                seen.Add(w);
            }

            if (needsRealign)
            {
                Grid.GridLayoutEngine.RealignSidebarWidgets(cols, config.Sidebar.Widgets);
            }
        }
        config.Sidebar.EnabledWidgetTypes = null;
    }

    private void SaveInternal(AppConfig config)
    {
        string? directory = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(config, JsonOptions);
        string tempPath = _configPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _configPath, overwrite: true);
    }
}
