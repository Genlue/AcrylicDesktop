using System.IO;
using System.Text.Json;
using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Countdown;

public sealed class CountdownConfigModel
{
    public string Title { get; set; } = "新年元旦";
    public DateTime TargetDate { get; set; } = new DateTime(DateTime.Now.Year + 1, 1, 1);
}

public sealed record CountdownSnapshot(
    string Title,
    DateTime TargetDate,
    int DaysRemaining,
    bool IsPast);

/// <summary>
/// Countdown event data source persisted locally and shared across Desktop and Sidebar.
/// </summary>
public sealed class CountdownDataSource : ObservableDataSource<CountdownSnapshot>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storagePath;
    private readonly object _sync = new();
    private CountdownConfigModel _config;
    private Timer? _timer;

    public override string SourceId => "countdown";

    public CountdownDataSource(string? storagePath = null)
        : base(new CountdownSnapshot("新年元旦", new DateTime(DateTime.Now.Year + 1, 1, 1), 0, false))
    {
        _storagePath = storagePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AcrylicDesktop",
            "countdown.json");

        _config = LoadOrSeed();
        PublishCurrent();
    }

    public override void Start()
    {
        if (_timer != null) return;
        PublishCurrent();
        _timer = new Timer(_ => PublishCurrent(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public override void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public void UpdateTarget(string title, DateTime targetDate)
    {
        string cleanTitle = string.IsNullOrWhiteSpace(title) ? "目标日" : title.Trim();
        lock (_sync)
        {
            _config = new CountdownConfigModel
            {
                Title = cleanTitle,
                TargetDate = targetDate.Date
            };
            Save();
        }
        PublishCurrent();
    }

    internal static CountdownSnapshot ComputeSnapshot(CountdownConfigModel cfg, DateTime? nowOverride = null)
    {
        var today = (nowOverride ?? DateTime.Now).Date;
        int diff = (cfg.TargetDate.Date - today).Days;
        return new CountdownSnapshot(cfg.Title, cfg.TargetDate.Date, Math.Abs(diff), diff < 0);
    }

    private void PublishCurrent()
    {
        CountdownSnapshot snap;
        lock (_sync)
        {
            snap = ComputeSnapshot(_config);
        }
        Publish(snap);
    }

    private CountdownConfigModel LoadOrSeed()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var loaded = JsonSerializer.Deserialize<CountdownConfigModel>(File.ReadAllText(_storagePath), JsonOptions);
                if (loaded != null && !string.IsNullOrWhiteSpace(loaded.Title))
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore read failures
        }

        return new CountdownConfigModel
        {
            Title = $"{DateTime.Now.Year + 1} 元旦",
            TargetDate = new DateTime(DateTime.Now.Year + 1, 1, 1)
        };
    }

    private void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = _storagePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_config, JsonOptions));
            File.Move(tmp, _storagePath, overwrite: true);
        }
        catch
        {
            // Ignore write errors
        }
    }
}
