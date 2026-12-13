using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AcrylicDesktop.Shell.Core;

/// <summary>
/// Manages Light/Dark Fluent theme, Windows accent color synchronization, and adjustable Acrylic opacity.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmSubKey = @"Software\Microsoft\Windows\DWM";
    private const string LightThemeUri = "pack://application:,,,/AcrylicDesktop;component/Controls/Themes/LightTheme.xaml";
    private const string DarkThemeUri = "pack://application:,,,/AcrylicDesktop;component/Controls/Themes/DarkTheme.xaml";

    private readonly SettingsService _settings;
    private bool _disposed;
    private bool _initialized;

    public bool IsDarkMode { get; private set; }
    public ThemePreference Preference => _settings.Current.Theme;
    public AccentPreference AccentPreference => _settings.Current.Accent;
    public int AcrylicOpacityPercent => Math.Clamp(_settings.Current.AcrylicOpacityPercent, 20, 95);

    public event EventHandler<bool>? ThemeChanged;

    public ThemeService(SettingsService settings)
    {
        _settings = settings;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        ApplyTheme(forceUpdate: true, raiseEvent: false);
    }

    public void SetPreference(ThemePreference preference)
    {
        if (_settings.Current.Theme == preference) return;
        _settings.Update(cfg => cfg.Theme = preference);
        ApplyTheme(forceUpdate: true, raiseEvent: true);
    }

    public void SetAccentPreference(AccentPreference accent)
    {
        if (_settings.Current.Accent == accent) return;
        _settings.Update(cfg => cfg.Accent = accent);
        ApplyTheme(forceUpdate: true, raiseEvent: true);
    }

    public void SetAcrylicOpacityPercent(int opacityPercent)
    {
        int clamped = Math.Clamp(opacityPercent, 20, 95);
        if (_settings.Current.AcrylicOpacityPercent == clamped) return;
        _settings.Update(cfg => cfg.AcrylicOpacityPercent = clamped);
        ApplyTheme(forceUpdate: true, raiseEvent: true);
    }

    public void RefreshSystemTheme()
    {
        if (_settings.Current.Theme == ThemePreference.System || _settings.Current.Accent == AccentPreference.System)
        {
            ApplyTheme(forceUpdate: true, raiseEvent: true);
        }
    }

    public Color GetAcrylicTintColor()
    {
        double ratio = AcrylicOpacityPercent / 100.0;
        byte alpha = (byte)Math.Clamp(Math.Round(ratio * 225.0), 32, 235);
        return IsDarkMode
            ? Color.FromArgb(alpha, 0x1C, 0x1C, 0x20)
            : Color.FromArgb(alpha, 0xFC, 0xFC, 0xFD);
    }

    public string GetThemeDisplayLabel() => Preference switch
    {
        ThemePreference.Light => "浅色",
        ThemePreference.Dark => "深色",
        _ => IsDarkMode ? "跟随系统(深色)" : "跟随系统(浅色)"
    };

    private void ApplyTheme(bool forceUpdate, bool raiseEvent)
    {
        bool targetDark = ResolveIsDark(_settings.Current.Theme);
        bool changed = !_initialized || forceUpdate || targetDark != IsDarkMode;
        IsDarkMode = targetDark;
        _initialized = true;

        if (!changed) return;

        var app = Application.Current;
        if (app != null)
        {
            ApplyThemeDictionary(app.Resources, targetDark);
            ApplyDynamicOverrides(app.Resources, targetDark, _settings.Current.Accent, AcrylicOpacityPercent);
            foreach (Window win in app.Windows)
            {
                win.InvalidateVisual();
            }
        }

        if (raiseEvent)
        {
            ThemeChanged?.Invoke(this, IsDarkMode);
        }
    }

    internal static void ApplyThemeDictionary(ResourceDictionary rootResources, bool isDark)
    {
        var merged = rootResources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            string src = merged[i].Source?.OriginalString ?? string.Empty;
            if (src.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }

        var nextDict = new ResourceDictionary
        {
            Source = new Uri(isDark ? DarkThemeUri : LightThemeUri, UriKind.Absolute)
        };
        merged.Insert(0, nextDict);
    }

    internal static void ApplyDynamicOverrides(
        ResourceDictionary rootResources,
        bool isDark,
        AccentPreference accentPref,
        int opacityPercent)
    {
        // Propagate all theme brushes directly on rootResources so DynamicResource & SetResourceReference
        // bindings across every window update synchronously in the same UI pass.
        if (rootResources.MergedDictionaries.Count > 0)
        {
            var activeThemeDict = rootResources.MergedDictionaries[0];
            foreach (var key in activeThemeDict.Keys)
            {
                if (activeThemeDict[key] is SolidColorBrush brush)
                {
                    rootResources[key] = new SolidColorBrush(brush.Color);
                }
            }
        }

        double ratio = Math.Clamp(opacityPercent, 20, 95) / 100.0;
        byte cardAlpha = (byte)Math.Clamp(Math.Round(ratio * (isDark ? 92.0 : 108.0)), 14, 145);
        byte menuAlpha = (byte)Math.Clamp(Math.Round(ratio * 220.0), 96, 235);

        rootResources["CardTintBrush"] = new SolidColorBrush(
            isDark ? Color.FromArgb(cardAlpha, 0x1E, 0x1E, 0x24) : Color.FromArgb(cardAlpha, 0xFF, 0xFF, 0xFF));
        rootResources["MenuBackgroundBrush"] = new SolidColorBrush(
            isDark ? Color.FromArgb(menuAlpha, 0x24, 0x24, 0x2A) : Color.FromArgb(menuAlpha, 0xFA, 0xFC, 0xFF));

        var accent = ResolveAccentColor(accentPref, isDark);
        var (hover, pressed) = ComputeAccentVariants(accent, isDark);
        var foreground = ChooseReadableForeground(accent);

        rootResources["AccentColor"] = accent;
        rootResources["AccentBrush"] = new SolidColorBrush(accent);
        rootResources["AccentHoverBrush"] = new SolidColorBrush(hover);
        rootResources["AccentPressedBrush"] = new SolidColorBrush(pressed);
        rootResources["AccentForegroundBrush"] = new SolidColorBrush(foreground);
        rootResources["GridHighlightFillBrush"] = new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B));
        rootResources["GridHighlightBorderBrush"] = new SolidColorBrush(Color.FromArgb(0xCC, accent.R, accent.G, accent.B));
    }

    internal static Color ResolveAccentColor(AccentPreference preference, bool isDark) => preference switch
    {
        AccentPreference.Blue => isDark ? Color.FromRgb(0x60, 0xCD, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8),
        AccentPreference.Purple => isDark ? Color.FromRgb(0xB4, 0x9B, 0xFF) : Color.FromRgb(0x6B, 0x4C, 0xC8),
        AccentPreference.Green => isDark ? Color.FromRgb(0x52, 0xD1, 0x8A) : Color.FromRgb(0x0E, 0x7A, 0x43),
        AccentPreference.Orange => isDark ? Color.FromRgb(0xFF, 0x9F, 0x43) : Color.FromRgb(0xC2, 0x59, 0x0A),
        AccentPreference.Rose => isDark ? Color.FromRgb(0xFF, 0x75, 0x97) : Color.FromRgb(0xC2, 0x2E, 0x59),
        _ => ReadSystemAccentColor(isDark)
    };

    private static Color ReadSystemAccentColor(bool isDark)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DwmSubKey);
            if (key?.GetValue("AccentColor") is int abgr)
            {
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return AdjustAccentForTheme(Color.FromRgb(r, g, b), isDark);
            }
            if (key?.GetValue("ColorizationColor") is int argb)
            {
                byte r = (byte)((argb >> 16) & 0xFF);
                byte g = (byte)((argb >> 8) & 0xFF);
                byte b = (byte)(argb & 0xFF);
                return AdjustAccentForTheme(Color.FromRgb(r, g, b), isDark);
            }
        }
        catch
        {
            // Ignore registry access error
        }

        return isDark ? Color.FromRgb(0x60, 0xCD, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8);
    }

    private static Color AdjustAccentForTheme(Color baseColor, bool isDark)
    {
        double lum = (0.2126 * baseColor.R + 0.7152 * baseColor.G + 0.0722 * baseColor.B) / 255.0;
        if (isDark && lum < 0.52)
        {
            return LerpColor(baseColor, Colors.White, 0.42);
        }
        if (!isDark && lum > 0.45)
        {
            return LerpColor(baseColor, Colors.Black, 0.38);
        }
        return baseColor;
    }

    private static (Color Hover, Color Pressed) ComputeAccentVariants(Color accent, bool isDark)
    {
        return isDark
            ? (LerpColor(accent, Colors.White, 0.16), LerpColor(accent, Colors.Black, 0.18))
            : (LerpColor(accent, Colors.White, 0.14), LerpColor(accent, Colors.Black, 0.18));
    }

    internal static Color ChooseReadableForeground(Color background)
    {
        double lum = (0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B) / 255.0;
        return lum > 0.58 ? Color.FromRgb(0x10, 0x14, 0x18) : Colors.White;
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        byte r = (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255);
        byte bl = (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255);
        return Color.FromRgb(r, g, bl);
    }

    internal static bool ResolveIsDark(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => true,
        ThemePreference.Light => false,
        _ => ReadSystemUsesDarkTheme()
    };

    private static bool ReadSystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeSubKey);
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // Default to dark if registry query fails
        }
        return true;
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Color)
        {
            Application.Current?.Dispatcher.BeginInvoke(RefreshSystemTheme);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
