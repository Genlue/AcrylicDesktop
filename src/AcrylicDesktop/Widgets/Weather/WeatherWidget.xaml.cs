using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AcrylicDesktop.Controls;
using AcrylicDesktop.DataSources.Weather;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Widgets.Weather;

public partial class WeatherWidget : UserControl
{
    private static readonly Brush SunBrush = new LinearGradientBrush(
        Color.FromRgb(0xFF, 0xD1, 0x66),
        Color.FromRgb(0xFF, 0x9F, 0x1C),
        new Point(0, 0),
        new Point(1, 1));

    private static readonly Brush MoonBrush = new LinearGradientBrush(
        Color.FromRgb(0xB8, 0xD4, 0xFF),
        Color.FromRgb(0x70, 0xA1, 0xFF),
        new Point(0, 0),
        new Point(1, 1));

    private static readonly Brush CloudLightBrush = new LinearGradientBrush(
        Color.FromRgb(0xFF, 0xFF, 0xFF),
        Color.FromRgb(0xCF, 0xD8, 0xE3),
        new Point(0, 0),
        new Point(0, 1));

    private static readonly Brush RainBrush = new SolidColorBrush(Color.FromRgb(0x4E, 0xA8, 0xDE));
    private static readonly Brush StormBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC3, 0x00));
    private static readonly Brush SnowBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xEE, 0xFF));

    private readonly WeatherDataSource _dataSource;
    private string _cityKey;

    public WeatherWidget(WeatherDataSource dataSource, string? customCity = null)
    {
        _dataSource = dataSource;
        _cityKey = WeatherDataSource.NormalizeKey(customCity);
        if (!string.IsNullOrWhiteSpace(customCity))
        {
            _dataSource.RegisterCustomCity(customCity);
        }

        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ApplySnapshot(_dataSource.GetForCityKey(_cityKey));
    }

    public void UpdateCustomCity(string? customCity)
    {
        _cityKey = WeatherDataSource.NormalizeKey(customCity);
        if (!string.IsNullOrWhiteSpace(customCity))
        {
            _dataSource.RegisterCustomCity(customCity);
        }
        ApplySnapshot(_dataSource.GetForCityKey(_cityKey));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _dataSource.SnapshotChanged += OnSnapshotChanged;
        ApplySnapshot(_dataSource.GetForCityKey(_cityKey));
        UpdateResponsiveLayout(new Size(ActualWidth, ActualHeight));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _dataSource.SnapshotChanged -= OnSnapshotChanged;
    }

    private void OnWidgetSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize);
    }

    private void UpdateResponsiveLayout(Size size)
    {
        var mode = WidgetResponsiveHelper.Classify(size);
        CompactLayout.Visibility = mode == WidgetLayoutMode.Compact ? Visibility.Visible : Visibility.Collapsed;
        WideLayout.Visibility = mode == WidgetLayoutMode.Wide ? Visibility.Visible : Visibility.Collapsed;
        LargeLayout.Visibility = mode == WidgetLayoutMode.Large ? Visibility.Visible : Visibility.Collapsed;
        CardContainer.Padding = mode == WidgetLayoutMode.Compact ? new Thickness(8) : new Thickness(14, 10, 14, 10);
    }

    private void OnSnapshotChanged(object? sender, IReadOnlyDictionary<string, WeatherSnapshot> snapshots)
    {
        if (snapshots.TryGetValue(_cityKey, out var snapshot))
        {
            Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
        }
    }

    private void ApplySnapshot(WeatherSnapshot snapshot)
    {
        CompactCity.Text = snapshot.CityName;
        WideCity.Text = snapshot.CityName;
        LargeCity.Text = snapshot.CityName;

        if (!snapshot.HasData)
        {
            CompactTemp.Text = "--°";
            CompactHumidity.Text = "--%";
            CompactCond.Text = snapshot.ConditionText;
            WideTemp.Text = "--°";
            WideCondition.Text = snapshot.ConditionText;
            WideRange.Text = "正在同步";
            WideFeelsLike.Text = "体感 --°";
            LargeTemp.Text = "--°";
            LargeCondBadge.Text = snapshot.ConditionText;
            LargeHighLow.Text = "最高 --°  最低 --°";
            LargeFeelsVal.Text = "--°";
            LargeHumidityVal.Text = "--%";
            LargeWindVal.Text = "-- km/h";
            WideCacheBadge.Visibility = Visibility.Collapsed;
            LargeCacheBadge.Visibility = Visibility.Collapsed;
            RenderAllIcons(WeatherConditionKind.PartlyCloudy, isDay: true);
            return;
        }

        string tempStr = $"{Math.Round(snapshot.TemperatureCelsius):0}°";
        string feelsStr = $"{Math.Round(snapshot.ApparentTemperature):0}°";
        string maxStr = $"{Math.Round(snapshot.TempMax):0}°";
        string minStr = $"{Math.Round(snapshot.TempMin):0}°";

        CompactTemp.Text = tempStr;
        CompactHumidity.Text = $"{snapshot.HumidityPercent}%";
        CompactCond.Text = $"{snapshot.ConditionText} · {minStr}~{maxStr}";

        WideTemp.Text = tempStr;
        WideCondition.Text = $"{snapshot.ConditionText} · {minStr}~{maxStr}";
        WideRange.Text = $"湿度 {snapshot.HumidityPercent}% · 风 {Math.Round(snapshot.WindSpeedKmh):0}km/h";
        WideFeelsLike.Text = $"体感 {feelsStr}";
        WideCacheBadge.Visibility = snapshot.IsCachedOffline ? Visibility.Visible : Visibility.Collapsed;

        LargeTemp.Text = tempStr;
        LargeCondBadge.Text = snapshot.ConditionText;
        LargeHighLow.Text = $"最高 {maxStr}  ·  最低 {minStr}";
        LargeFeelsVal.Text = feelsStr;
        LargeHumidityVal.Text = $"{snapshot.HumidityPercent}%";
        LargeWindVal.Text = $"{Math.Round(snapshot.WindSpeedKmh):0} km/h";
        LargeCacheBadge.Visibility = snapshot.IsCachedOffline ? Visibility.Visible : Visibility.Collapsed;

        RenderAllIcons(snapshot.ConditionKind, snapshot.IsDay);
    }

    private void RenderAllIcons(WeatherConditionKind kind, bool isDay)
    {
        ApplyGlyph(CompactSunHalo, CompactIconBack, CompactIconFront, kind, isDay);
        ApplyGlyph(WideSunHalo, WideIconBack, WideIconFront, kind, isDay);
        ApplyGlyph(LargeSunHalo, LargeIconBack, LargeIconFront, kind, isDay);
    }

    private static void ApplyGlyph(Ellipse halo, Path back, Path front, WeatherConditionKind kind, bool isDay)
    {
        halo.Visibility = Visibility.Collapsed;
        back.Visibility = Visibility.Visible;
        front.Visibility = Visibility.Collapsed;
        back.Stroke = null;
        back.StrokeThickness = 0;

        switch (kind)
        {
            case WeatherConditionKind.Clear:
                if (isDay)
                {
                    halo.Visibility = Visibility.Visible;
                    back.Fill = SunBrush;
                    back.Stroke = SunBrush;
                    back.StrokeThickness = 2.0;
                    back.Data = Geometry.Parse("M16,9.5A6.5,6.5 0 1,1 9.5,16A6.5,6.5 0 0,1 16,9.5M16,3V6M16,26V29M6.8,6.8L8.9,8.9M23.1,23.1L25.2,25.2M3,16H6M26,16H29M6.8,25.2L8.9,23.1M23.1,8.9L25.2,6.8Z");
                }
                else
                {
                    back.Fill = MoonBrush;
                    back.Data = Geometry.Parse("M22.5,20.2A8.5,8.5 0 0,1 11.8,9.5A8.5,8.5 0 1,0 22.5,20.2Z");
                }
                break;

            case WeatherConditionKind.PartlyCloudy:
                back.Fill = isDay ? SunBrush : MoonBrush;
                back.Stroke = isDay ? SunBrush : null;
                back.StrokeThickness = isDay ? 1.6 : 0;
                back.Data = Geometry.Parse(isDay
                    ? "M11.5,7.5A4.2,4.2 0 1,1 7.3,11.7A4.2,4.2 0 0,1 11.5,7.5M11.5,3V5M5,11.7H3M6.9,7.1L5.5,5.7M16.1,7.1L17.5,5.7"
                    : "M15,7.5A4.8,4.8 0 0,1 9.2,12.8A4.8,4.8 0 1,0 15,7.5Z");
                front.Visibility = Visibility.Visible;
                front.Fill = CloudLightBrush;
                front.Data = Geometry.Parse("M10.5,24.5H23A4.8,4.8 0 0,0 23.8,15.1A6.8,6.8 0 0,0 10.6,13.2A5.6,5.6 0 0,0 10.5,24.5Z");
                break;

            case WeatherConditionKind.Overcast:
            case WeatherConditionKind.Fog:
                back.Visibility = Visibility.Collapsed;
                front.Visibility = Visibility.Visible;
                front.Fill = CloudLightBrush;
                front.Data = Geometry.Parse("M8.5,23H23.5A5.2,5.2 0 0,0 24.3,12.8A7.2,7.2 0 0,0 10.2,10.9A5.8,5.8 0 0,0 8.5,23Z");
                break;

            case WeatherConditionKind.Rain:
            case WeatherConditionKind.Thunderstorm:
                front.Visibility = Visibility.Visible;
                front.Fill = CloudLightBrush;
                front.Data = Geometry.Parse("M8.5,19.5H23.5A5,5 0 0,0 24.2,9.8A6.8,6.8 0 0,0 10.4,8A5.5,5.5 0 0,0 8.5,19.5Z");
                back.Fill = kind == WeatherConditionKind.Thunderstorm ? StormBrush : RainBrush;
                back.Stroke = kind == WeatherConditionKind.Thunderstorm ? StormBrush : RainBrush;
                back.StrokeThickness = 2.0;
                back.Data = Geometry.Parse(kind == WeatherConditionKind.Thunderstorm
                    ? "M16.5,20L13.5,25H16.8L14.8,29.5M10,22L8.8,26M22.5,22L21.3,26"
                    : "M10.5,22L9.2,26.5M16,22L14.7,26.5M21.5,22L20.2,26.5");
                break;

            case WeatherConditionKind.Snow:
                front.Visibility = Visibility.Visible;
                front.Fill = CloudLightBrush;
                front.Data = Geometry.Parse("M8.5,19.5H23.5A5,5 0 0,0 24.2,9.8A6.8,6.8 0 0,0 10.4,8A5.5,5.5 0 0,0 8.5,19.5Z");
                back.Fill = SnowBrush;
                back.Stroke = SnowBrush;
                back.StrokeThickness = 2.2;
                back.Data = Geometry.Parse("M10.5,24A0.9,0.9 0 1,1 10.49,24M16,25.5A0.9,0.9 0 1,1 15.99,25.5M21.5,24A0.9,0.9 0 1,1 21.49,24");
                break;
        }
    }
}

public sealed class WeatherWidgetDefinition : IWidgetDefinition
{
    public const string TypeKey = "weather";

    public string WidgetType => TypeKey;
    public string DisplayName => "天气";
    public string Category => "生活与资讯";
    public string Description => "实时气温、今日高低温、体感风速与多云雨雪矢量图标";
    public bool SupportsCustomCity => true;
    public int DefaultColumnSpan => 2;
    public int DefaultRowSpan => 1;

    public IReadOnlyList<WidgetSizePreset> SizePresets { get; } =
    [
        new WidgetSizePreset("紧凑 1×1", 1, 1, 118),
        new WidgetSizePreset("标准 2×1", 2, 1, 132),
        new WidgetSizePreset("大图 2×2", 2, 2, 184),
        new WidgetSizePreset("宽屏 3×1", 3, 1, 132)
    ];

    public FrameworkElement CreateView(WidgetContext context)
    {
        var source = context.DataProvider.GetRequired<WeatherDataSource>();
        return new WeatherWidget(source, context.CustomCity);
    }
}
