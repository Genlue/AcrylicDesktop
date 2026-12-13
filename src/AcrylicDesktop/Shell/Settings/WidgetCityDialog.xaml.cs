using System.Windows;
using System.Windows.Interop;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Native;

namespace AcrylicDesktop.Shell.Settings;

public partial class WidgetCityDialog : Window
{
    private readonly ThemeService _themeService;

    public string? ResultCity { get; private set; }
    public bool WasAccepted { get; private set; }

    public WidgetCityDialog(ThemeService themeService, string? currentCustomCity)
    {
        _themeService = themeService;
        InitializeComponent();
        CityInputBox.Text = currentCustomCity ?? string.Empty;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeDesktopHelper.ApplyAcrylicEffect(
                this,
                _themeService.IsDarkMode,
                _themeService.GetAcrylicTintColor(),
                Win32Interop.DWMWCP_ROUND);
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        string val = CityInputBox.Text.Trim();
        ResultCity = string.IsNullOrWhiteSpace(val) ? null : val;
        WasAccepted = true;
        Close();
    }

    private void OnFollowDefaultClick(object sender, RoutedEventArgs e)
    {
        ResultCity = null;
        WasAccepted = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        WasAccepted = false;
        Close();
    }
}
