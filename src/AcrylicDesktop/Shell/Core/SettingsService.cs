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
        MigrateSidebarWidgets(defaults);
        SaveInternal(defaults);
        return defaults;
    }

    private static void MigrateSidebarWidgets(AppConfig config)
    {
        if (config.Sidebar.Widgets.Count == 0)
        {
            var legacy = config.Sidebar.EnabledWidgetTypes;
            var seed = legacy is { Count: > 0 } ? legacy : ["clock", "weather"];
            foreach (string typeKey in seed)
            {
                if (!string.IsNullOrWhiteSpace(typeKey))
                {
                    config.Sidebar.Widgets.Add(new SidebarWidgetItemConfig
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        WidgetType = typeKey,
                        HeightDip = 136
                    });
                }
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
