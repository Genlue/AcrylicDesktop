using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Weather;

public enum WeatherConditionKind
{
    Clear,
    PartlyCloudy,
    Overcast,
    Fog,
    Rain,
    Snow,
    Thunderstorm
}

public sealed record WeatherSnapshot(
    string CityName,
    double TemperatureCelsius,
    int WeatherCode,
    string ConditionText,
    WeatherConditionKind ConditionKind,
    bool IsDay,
    int HumidityPercent,
    DateTimeOffset UpdatedAt,
    bool IsCachedOffline,
    bool HasData,
    double ApparentTemperature = 0,
    double WindSpeedKmh = 0,
    double TempMax = 0,
    double TempMin = 0);

/// <summary>
/// Multi-city weather data source powered by Open-Meteo (zero API key),
/// supporting a global default city controlled by Software Settings plus optional per-widget city overrides,
/// shared deduplicated caching, and offline resilience.
/// </summary>
public sealed class WeatherDataSource : ObservableDataSource<IReadOnlyDictionary<string, WeatherSnapshot>>
{
    public const string DefaultCityKey = "default";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private readonly Func<(string CityQuery, double? Lat, double? Lon, string ResolvedCity, int IntervalMinutes)> _defaultOptionsProvider;
    private readonly Action<string, double, double>? _onDefaultLocationResolved;

    private readonly Dictionary<string, WeatherSnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _trackedCityQueries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _mapSync = new();

    private CancellationTokenSource? _cts;
    private Timer? _timer;
    private int _refreshGate;

    public override string SourceId => "weather";

    public WeatherDataSource(
        Func<(string CityQuery, double? Lat, double? Lon, string ResolvedCity, int IntervalMinutes)> defaultOptionsProvider,
        Action<string, double, double>? onDefaultLocationResolved = null,
        string? cachePath = null,
        HttpClient? httpClient = null)
        : base(new Dictionary<string, WeatherSnapshot>(StringComparer.OrdinalIgnoreCase))
    {
        _defaultOptionsProvider = defaultOptionsProvider;
        _onDefaultLocationResolved = onDefaultLocationResolved;
        _cachePath = cachePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AcrylicDesktop",
            "weather-cache.json");

        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AcrylicDesktop/1.0");

        LoadCacheIntoMap();
    }

    public static string NormalizeKey(string? customCity)
    {
        return string.IsNullOrWhiteSpace(customCity)
            ? DefaultCityKey
            : $"city:{customCity.Trim()}";
    }

    public WeatherSnapshot GetForCityKey(string key)
    {
        lock (_mapSync)
        {
            if (_snapshots.TryGetValue(key, out var snap))
            {
                return snap;
            }
        }

        return new WeatherSnapshot(
            CityName: "获取位置...",
            TemperatureCelsius: 0,
            WeatherCode: 0,
            ConditionText: "同步天气中",
            ConditionKind: WeatherConditionKind.PartlyCloudy,
            IsDay: true,
            HumidityPercent: 0,
            UpdatedAt: DateTimeOffset.MinValue,
            IsCachedOffline: false,
            HasData: false);
    }

    public void RegisterCustomCity(string? customCity)
    {
        if (string.IsNullOrWhiteSpace(customCity)) return;
        string trimmed = customCity.Trim();
        bool added;
        lock (_mapSync)
        {
            added = _trackedCityQueries.Add(trimmed);
        }

        if (added && _cts != null)
        {
            _ = FetchCustomCityAsync(trimmed, _cts.Token);
        }
    }

    public override void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();

        int intervalMin = Math.Clamp(_defaultOptionsProvider().IntervalMinutes, 5, 180);
        _timer = new Timer(
            _ => _ = RefreshAllAsync(_cts.Token),
            null,
            TimeSpan.Zero,
            TimeSpan.FromMinutes(intervalMin));
    }

    public override void Stop()
    {
        _timer?.Dispose();
        _timer = null;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public override void RefreshNow()
    {
        var token = _cts?.Token ?? CancellationToken.None;
        _ = RefreshAllAsync(token);
    }

    public async Task<bool> SetDefaultCityAndRefreshAsync(string cityQuery, CancellationToken ct = default)
    {
        string normalized = string.IsNullOrWhiteSpace(cityQuery) ? "auto" : cityQuery.Trim();
        try
        {
            var (cityName, lat, lon) = await ResolveCoordinatesAsync(normalized, ct).ConfigureAwait(false);
            _onDefaultLocationResolved?.Invoke(cityName, lat, lon);
            var snapshot = await FetchWeatherForCoordsAsync(cityName, lat, lon, ct).ConfigureAwait(false);
            SetSnapshot(DefaultCityKey, snapshot);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> SetCustomCityAndRefreshAsync(string customCity, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(customCity)) return false;
        string trimmed = customCity.Trim();
        lock (_mapSync)
        {
            _trackedCityQueries.Add(trimmed);
        }
        return await FetchCustomCityAsync(trimmed, ct).ConfigureAwait(false);
    }

    private async Task RefreshAllAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _refreshGate, 1) == 1) return;
        try
        {
            await FetchDefaultAsync(ct).ConfigureAwait(false);

            List<string> customs;
            lock (_mapSync)
            {
                customs = _trackedCityQueries.ToList();
            }

            foreach (string city in customs)
            {
                if (ct.IsCancellationRequested) break;
                await FetchCustomCityAsync(city, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshGate, 0);
        }
    }

    private async Task FetchDefaultAsync(CancellationToken ct)
    {
        try
        {
            var opts = _defaultOptionsProvider();
            string cityName = opts.ResolvedCity;
            double? lat = opts.Lat;
            double? lon = opts.Lon;

            if (lat == null || lon == null || string.IsNullOrWhiteSpace(cityName))
            {
                var resolved = await ResolveCoordinatesAsync(opts.CityQuery, ct).ConfigureAwait(false);
                cityName = resolved.CityName;
                lat = resolved.Lat;
                lon = resolved.Lon;
                _onDefaultLocationResolved?.Invoke(cityName, lat.Value, lon.Value);
            }

            var snapshot = await FetchWeatherForCoordsAsync(cityName, lat.Value, lon.Value, ct).ConfigureAwait(false);
            SetSnapshot(DefaultCityKey, snapshot);
        }
        catch
        {
            MarkOffline(DefaultCityKey);
        }
    }

    private async Task<bool> FetchCustomCityAsync(string cityQuery, CancellationToken ct)
    {
        string key = NormalizeKey(cityQuery);
        try
        {
            var geo = await GeocodeCityAsync(cityQuery, ct).ConfigureAwait(false);
            if (geo == null) return false;
            var snapshot = await FetchWeatherForCoordsAsync(geo.Value.CityName, geo.Value.Lat, geo.Value.Lon, ct).ConfigureAwait(false);
            SetSnapshot(key, snapshot);
            return true;
        }
        catch
        {
            MarkOffline(key);
            return false;
        }
    }

    private async Task<WeatherSnapshot> FetchWeatherForCoordsAsync(string cityName, double lat, double lon, CancellationToken ct)
    {
        string url = string.Format(
            CultureInfo.InvariantCulture,
            "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}&current=temperature_2m,relative_humidity_2m,apparent_temperature,wind_speed_10m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&forecast_days=1&timezone=auto",
            lat, lon);

        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var current = root.GetProperty("current");
        double temp = current.GetProperty("temperature_2m").GetDouble();
        int code = current.GetProperty("weather_code").GetInt32();
        bool isDay = current.TryGetProperty("is_day", out var dayProp) && dayProp.GetInt32() == 1;
        int humidity = current.TryGetProperty("relative_humidity_2m", out var humProp) ? humProp.GetInt32() : 0;
        double feelsLike = current.TryGetProperty("apparent_temperature", out var appProp) ? appProp.GetDouble() : temp;
        double wind = current.TryGetProperty("wind_speed_10m", out var windProp) ? windProp.GetDouble() : 0;

        double tempMax = temp;
        double tempMin = temp;
        if (root.TryGetProperty("daily", out var daily))
        {
            if (daily.TryGetProperty("temperature_2m_max", out var maxArr) && maxArr.GetArrayLength() > 0)
            {
                tempMax = maxArr[0].GetDouble();
            }
            if (daily.TryGetProperty("temperature_2m_min", out var minArr) && minArr.GetArrayLength() > 0)
            {
                tempMin = minArr[0].GetDouble();
            }
        }

        var (condText, condKind) = MapWmoCode(code);
        return new WeatherSnapshot(
            CityName: cityName,
            TemperatureCelsius: temp,
            WeatherCode: code,
            ConditionText: condText,
            ConditionKind: condKind,
            IsDay: isDay,
            HumidityPercent: humidity,
            UpdatedAt: DateTimeOffset.Now,
            IsCachedOffline: false,
            HasData: true,
            ApparentTemperature: feelsLike,
            WindSpeedKmh: wind,
            TempMax: tempMax,
            TempMin: tempMin);
    }

    private async Task<(string CityName, double Lat, double Lon)> ResolveCoordinatesAsync(string cityQuery, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(cityQuery) &&
            !string.Equals(cityQuery, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var geo = await GeocodeCityAsync(cityQuery, ct).ConfigureAwait(false);
            if (geo != null) return geo.Value;
        }

        try
        {
            using var resp = await _http.GetAsync("https://get.geojs.io/v1/ip/geo.json", ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                string? rawCity = root.TryGetProperty("city", out var cProp) ? cProp.GetString() : null;
                string? latStr = root.TryGetProperty("latitude", out var latProp) ? latProp.GetString() : null;
                string? lonStr = root.TryGetProperty("longitude", out var lonProp) ? lonProp.GetString() : null;

                if (double.TryParse(latStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                    double.TryParse(lonStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
                {
                    string localizedName = !string.IsNullOrWhiteSpace(rawCity) ? rawCity : "本地";
                    if (!string.IsNullOrWhiteSpace(rawCity))
                    {
                        var localized = await GeocodeCityAsync(rawCity, ct).ConfigureAwait(false);
                        if (localized != null && !string.IsNullOrWhiteSpace(localized.Value.CityName))
                        {
                            localizedName = localized.Value.CityName;
                        }
                    }
                    return (localizedName, lat, lon);
                }
            }
        }
        catch
        {
            // Fall through to safe default
        }

        return ("北京", 39.9042, 116.4074);
    }

    private async Task<(string CityName, double Lat, double Lon)?> GeocodeCityAsync(string name, CancellationToken ct)
    {
        try
        {
            string url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name)}&count=1&language=zh&format=json";
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            {
                return null;
            }

            var first = results[0];
            string resolvedName = first.GetProperty("name").GetString() ?? name;
            double lat = first.GetProperty("latitude").GetDouble();
            double lon = first.GetProperty("longitude").GetDouble();
            return (resolvedName, lat, lon);
        }
        catch
        {
            return null;
        }
    }

    internal static (string Text, WeatherConditionKind Kind) MapWmoCode(int code) => code switch
    {
        0 => ("晴", WeatherConditionKind.Clear),
        1 or 2 => ("少云", WeatherConditionKind.PartlyCloudy),
        3 => ("阴", WeatherConditionKind.Overcast),
        45 or 48 => ("雾", WeatherConditionKind.Fog),
        51 or 53 or 55 or 56 or 57 => ("毛毛雨", WeatherConditionKind.Rain),
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => ("雨", WeatherConditionKind.Rain),
        71 or 73 or 75 or 77 or 85 or 86 => ("雪", WeatherConditionKind.Snow),
        95 or 96 or 99 => ("雷阵雨", WeatherConditionKind.Thunderstorm),
        _ => ("多云", WeatherConditionKind.PartlyCloudy)
    };

    private void SetSnapshot(string key, WeatherSnapshot snapshot)
    {
        Dictionary<string, WeatherSnapshot> copy;
        lock (_mapSync)
        {
            _snapshots[key] = snapshot;
            copy = new Dictionary<string, WeatherSnapshot>(_snapshots, StringComparer.OrdinalIgnoreCase);
        }
        SaveCache(copy);
        Publish(copy);
    }

    private void MarkOffline(string key)
    {
        Dictionary<string, WeatherSnapshot>? copy = null;
        lock (_mapSync)
        {
            if (_snapshots.TryGetValue(key, out var existing) && existing.HasData && !existing.IsCachedOffline)
            {
                _snapshots[key] = existing with { IsCachedOffline = true };
                copy = new Dictionary<string, WeatherSnapshot>(_snapshots, StringComparer.OrdinalIgnoreCase);
            }
        }
        if (copy != null)
        {
            Publish(copy);
        }
    }

    private void LoadCacheIntoMap()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;
            string json = File.ReadAllText(_cachePath);
            if (string.IsNullOrWhiteSpace(json)) return;

            // Support migrating single-snapshot cache or dictionary cache
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("CityName", out _))
            {
                var single = JsonSerializer.Deserialize<WeatherSnapshot>(json, JsonOptions);
                if (single != null && single.HasData)
                {
                    _snapshots[DefaultCityKey] = single with { IsCachedOffline = true };
                }
            }
            else
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, WeatherSnapshot>>(json, JsonOptions);
                if (map != null)
                {
                    foreach (var kv in map)
                    {
                        if (kv.Value.HasData)
                        {
                            _snapshots[kv.Key] = kv.Value with { IsCachedOffline = true };
                        }
                    }
                }
            }

            if (_snapshots.Count > 0)
            {
                Publish(new Dictionary<string, WeatherSnapshot>(_snapshots, StringComparer.OrdinalIgnoreCase));
            }
        }
        catch
        {
            // Ignore unreadable cache
        }
    }

    private void SaveCache(Dictionary<string, WeatherSnapshot> map)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = JsonSerializer.Serialize(map, JsonOptions);
            string tmp = _cachePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch
        {
            // Ignore cache write errors
        }
    }
}
