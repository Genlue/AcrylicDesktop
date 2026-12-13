using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AcrylicDesktop.DataSources.Weather;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Desktop;
using AcrylicDesktop.Shell.Grid;
using AcrylicDesktop.Shell.Hotkey;
using AcrylicDesktop.Shell.Library;
using AcrylicDesktop.Shell.Native;
using AcrylicDesktop.Shell.Sidebar;
using AcrylicDesktop.Shell.Tray;
using AcrylicDesktop.Widgets.Abstractions;

namespace AcrylicDesktop.Shell.Settings;

public partial class SoftwareSettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly ThemeService _themeService;
    private readonly DesktopWindowManager _desktopManager;
    private readonly MonitorService _monitorService;
    private readonly WeatherDataSource _weatherDataSource;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly SidebarWindow _sidebarWindow;
    private readonly TrayIconService _trayIconService;
    private readonly WidgetRegistry _widgetRegistry;

    private string _selectedMonitorId = string.Empty;
    private string _pendingHotkeyText = string.Empty;
    private int _activeTabIndex;
    private bool _suppressEvents;

    public event EventHandler<(LibraryTargetKind Target, string? MonitorId)>? OpenLibraryRequested;

    public SoftwareSettingsWindow(
        SettingsService settingsService,
        StartupService startupService,
        ThemeService themeService,
        DesktopWindowManager desktopManager,
        MonitorService monitorService,
        WeatherDataSource weatherDataSource,
        GlobalHotkeyService hotkeyService,
        SidebarWindow sidebarWindow,
        TrayIconService trayIconService,
        WidgetRegistry widgetRegistry)
    {
        _settingsService = settingsService;
        _startupService = startupService;
        _themeService = themeService;
        _desktopManager = desktopManager;
        _monitorService = monitorService;
        _weatherDataSource = weatherDataSource;
        _hotkeyService = hotkeyService;
        _sidebarWindow = sidebarWindow;
        _trayIconService = trayIconService;
        _widgetRegistry = widgetRegistry;

        InitializeComponent();

        _selectedMonitorId = (_monitorService.Monitors.FirstOrDefault(m => m.IsPrimary)
                              ?? _monitorService.Monitors.FirstOrDefault())?.StableId ?? string.Empty;

        LoadValuesFromConfig();

        _themeService.ThemeChanged += OnThemeChanged;
        _desktopManager.LockStateChanged += OnLockStateChanged;
        _desktopManager.LayoutsChanged += OnLayoutsChanged;
        _sidebarWindow.WidgetsChanged += OnSidebarWidgetsChanged;
        _monitorService.MonitorsChanged += OnMonitorsChanged;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyAcrylic();
    }

    protected override void OnClosed(EventArgs e)
    {
        _themeService.ThemeChanged -= OnThemeChanged;
        _desktopManager.LockStateChanged -= OnLockStateChanged;
        _desktopManager.LayoutsChanged -= OnLayoutsChanged;
        _sidebarWindow.WidgetsChanged -= OnSidebarWidgetsChanged;
        _monitorService.MonitorsChanged -= OnMonitorsChanged;
        base.OnClosed(e);
    }

    private void OnSidebarWidgetsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(RebuildSidebarWidgetsList);
    }

    private void OnThemeChanged(object? sender, bool isDark)
    {
        ApplyAcrylic();
        SwitchTab(_activeTabIndex);
        UpdateThemeAndAccentButtons();
        UpdateSystemButtons();
        RebuildMonitorSelector();
        InvalidateVisual();
    }

    private void OnLockStateChanged(object? sender, bool isLocked) => UpdateLockButtons(isLocked);

    private void OnLayoutsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(RebuildMonitorWidgetsList);
    }

    private void OnMonitorsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_monitorService.Monitors.Any(m => string.Equals(m.StableId, _selectedMonitorId, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedMonitorId = (_monitorService.Monitors.FirstOrDefault(m => m.IsPrimary)
                                      ?? _monitorService.Monitors.FirstOrDefault())?.StableId ?? string.Empty;
            }
            RebuildMonitorSelector();
            LoadSelectedMonitorGrid();
            RebuildMonitorWidgetsList();
        });
    }

    private void ApplyAcrylic()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        NativeDesktopHelper.ApplyAcrylicEffect(
            this,
            _themeService.IsDarkMode,
            _themeService.GetAcrylicTintColor(),
            Win32Interop.DWMWCP_ROUND);
    }

    private void LoadValuesFromConfig()
    {
        _suppressEvents = true;
        var cfg = _settingsService.Current;

        OpacitySlider.Value = Math.Clamp(cfg.AcrylicOpacityPercent, 20, 95);
        OpacityValueText.Text = $"{(int)OpacitySlider.Value}%";

        UpdateLockButtons(cfg.IsLocked);
        UpdateThemeAndAccentButtons();
        RebuildMonitorSelector();
        LoadSelectedMonitorGrid();
        RebuildMonitorWidgetsList();

        _pendingHotkeyText = cfg.Sidebar.Hotkey;
        HotkeyTextBox.Text = cfg.Sidebar.Hotkey;
        LoadSidebarGridControls();
        RebuildSidebarWidgetsList();

        CityTextBox.Text = string.Equals(cfg.Weather.CityQuery, "auto", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : cfg.Weather.CityQuery;

        var defaultSnap = _weatherDataSource.GetForCityKey(WeatherDataSource.DefaultCityKey);
        string currentCity = string.IsNullOrWhiteSpace(cfg.Weather.ResolvedCityName)
            ? defaultSnap.CityName
            : cfg.Weather.ResolvedCityName;
        CityStatusText.Text = $"当前默认城市：{currentCity}";

        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0";
        NavVersionText.Text = $"版本 {version}";
        AppVersionDetailText.Text = $"版本号：{version} · Windows 11 桌面与侧边栏小组件";
        UpdateSystemButtons();

        _suppressEvents = false;
    }

    private void RebuildMonitorSelector()
    {
        MonitorSelectorPanel.Children.Clear();
        var accentStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        int index = 1;
        foreach (var mon in _monitorService.Monitors)
        {
            string tag = mon.IsPrimary ? "主屏" : $"副屏{index}";
            string label = $"{tag} · {mon.Bounds.Width}×{mon.Bounds.Height} ({mon.ScalePercent}%)";
            bool selected = string.Equals(mon.StableId, _selectedMonitorId, StringComparison.OrdinalIgnoreCase);

            var btn = new Button
            {
                Content = label,
                Margin = new Thickness(0, 0, 8, 6),
                Style = selected ? accentStyle : normalStyle
            };
            string capturedId = mon.StableId;
            btn.Click += (_, _) =>
            {
                _selectedMonitorId = capturedId;
                RebuildMonitorSelector();
                LoadSelectedMonitorGrid();
                RebuildMonitorWidgetsList();
            };
            MonitorSelectorPanel.Children.Add(btn);
            index++;
        }
    }

    private void LoadSelectedMonitorGrid()
    {
        _suppressEvents = true;
        var grid = _desktopManager.GetMonitorGridConfig(_selectedMonitorId);

        ColumnsSlider.Value = Math.Clamp(grid.Columns, 4, 24);
        GapSlider.Value = Math.Clamp(grid.CellGap, 0, 36);
        MarginSlider.Value = Math.Clamp(grid.ScreenMargin, 0, 72);

        var monitor = _monitorService.Monitors.FirstOrDefault(m =>
            string.Equals(m.StableId, _selectedMonitorId, StringComparison.OrdinalIgnoreCase));

        if (monitor != null)
        {
            var metrics = GridLayoutEngine.ComputeMetrics(monitor, grid);
            RowsSlider.Maximum = Math.Max(1, metrics.MaxFittingRows);
            RowsSlider.Value = Math.Clamp(grid.Rows, 1, metrics.MaxFittingRows);
            RowsLabelText.Text = $"行数（当前屏幕最多 {metrics.MaxFittingRows} 行）";
            int cellDip = (int)Math.Round(metrics.CellSizePx / monitor.ScaleFactor);
            GridSquareInfoText.Text = $"单格正方形：{cellDip} × {cellDip} (逻辑像素)";
        }
        else
        {
            RowsSlider.Value = Math.Clamp(grid.Rows, 1, 16);
        }

        UpdateSliderTexts();
        _suppressEvents = false;
    }

    private void RebuildMonitorWidgetsList()
    {
        MonitorWidgetsListPanel.Children.Clear();
        if (!_settingsService.Current.MonitorLayouts.TryGetValue(_selectedMonitorId, out var layout) ||
            layout.Widgets.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = "该屏幕尚未放置桌面组件，点击上方按钮即可添加。",
                FontSize = 12
            };
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            MonitorWidgetsListPanel.Children.Add(emptyText);
            return;
        }

        foreach (var w in layout.Widgets.ToList())
        {
            var def = _widgetRegistry.Get(w.WidgetType);
            string title = def?.DisplayName ?? w.WidgetType;
            string extra = string.IsNullOrWhiteSpace(w.CustomCity) ? string.Empty : $" · 独立城市:{w.CustomCity}";
            string info = $"第{w.Column + 1}列 第{w.Row + 1}行 · {w.ColumnSpan}×{w.RowSpan}格{extra}";

            var row = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 3, 0, 3) };
            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleBlock = new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
            var infoBlock = new TextBlock { Text = info, FontSize = 11 };
            infoBlock.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            textStack.Children.Add(titleBlock);
            textStack.Children.Add(infoBlock);
            DockPanel.SetDock(textStack, Dock.Left);
            row.Children.Add(textStack);

            var removeBtn = new Button
            {
                Content = "移除",
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11.5
            };
            removeBtn.SetResourceReference(FrameworkElement.StyleProperty, "FluentButtonStyle");
            string capturedWidgetId = w.Id;
            removeBtn.Click += (_, _) => _desktopManager.RemoveWidget(capturedWidgetId);
            DockPanel.SetDock(removeBtn, Dock.Right);
            row.Children.Add(removeBtn);

            MonitorWidgetsListPanel.Children.Add(row);
        }
    }

    private void RebuildSidebarWidgetsList()
    {
        SidebarWidgetsListPanel.Children.Clear();
        var items = _settingsService.Current.Sidebar.Widgets;

        if (items.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = "侧边栏暂无组件，点击上方按钮从小组件库添加。",
                FontSize = 12
            };
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            SidebarWidgetsListPanel.Children.Add(emptyText);
            return;
        }

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var def = _widgetRegistry.Get(item.WidgetType);
            string title = def?.DisplayName ?? item.WidgetType;
            string cityInfo = string.IsNullOrWhiteSpace(item.CustomCity) ? "跟随默认城市" : $"独立城市:{item.CustomCity}";
            string gridInfo = $"位置 ({item.Column + 1}, {item.Row + 1}) · 大小 {item.ColumnSpan}×{item.RowSpan}";
            string sub = def?.SupportsCustomCity == true ? $"{gridInfo} · {cityInfo}" : gridInfo;

            var row = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 4, 0, 4) };
            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleBlock = new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
            var subBlock = new TextBlock { Text = sub, FontSize = 11 };
            subBlock.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            textStack.Children.Add(titleBlock);
            textStack.Children.Add(subBlock);
            DockPanel.SetDock(textStack, Dock.Left);
            row.Children.Add(textStack);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string capturedId = item.Id;

            if (def?.SupportsCustomCity == true)
            {
                var cityBtn = new Button { Content = "城市", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 4, 0), FontSize = 11.5 };
                cityBtn.SetResourceReference(FrameworkElement.StyleProperty, "FluentButtonStyle");
                cityBtn.Click += (_, _) => _sidebarWindow.ConfigureWidgetCity(capturedId);
                actions.Children.Add(cityBtn);
            }

            var removeBtn = new Button { Content = "移除", Padding = new Thickness(10, 3, 10, 3), FontSize = 11.5 };
            removeBtn.SetResourceReference(FrameworkElement.StyleProperty, "FluentButtonStyle");
            removeBtn.Click += (_, _) => _sidebarWindow.RemoveWidgetInstance(capturedId);
            actions.Children.Add(removeBtn);

            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);

            SidebarWidgetsListPanel.Children.Add(row);
        }
    }

    private void UpdateThemeAndAccentButtons()
    {
        var accentStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        ThemeSystemBtn.Style = _themeService.Preference == ThemePreference.System ? accentStyle : normalStyle;
        ThemeLightBtn.Style = _themeService.Preference == ThemePreference.Light ? accentStyle : normalStyle;
        ThemeDarkBtn.Style = _themeService.Preference == ThemePreference.Dark ? accentStyle : normalStyle;

        var a = _themeService.AccentPreference;
        AccentSystemBtn.Style = a == AccentPreference.System ? accentStyle : normalStyle;
        AccentBlueBtn.Style = a == AccentPreference.Blue ? accentStyle : normalStyle;
        AccentPurpleBtn.Style = a == AccentPreference.Purple ? accentStyle : normalStyle;
        AccentGreenBtn.Style = a == AccentPreference.Green ? accentStyle : normalStyle;
        AccentOrangeBtn.Style = a == AccentPreference.Orange ? accentStyle : normalStyle;
        AccentRoseBtn.Style = a == AccentPreference.Rose ? accentStyle : normalStyle;
    }

    private void SwitchTab(int index)
    {
        _activeTabIndex = index;
        var accentStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        AppearancePanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        GridPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        SidebarPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        WeatherPanel.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        SystemPanel.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;

        NavAppearanceBtn.Style = index == 0 ? accentStyle : normalStyle;
        NavGridBtn.Style = index == 1 ? accentStyle : normalStyle;
        NavSidebarBtn.Style = index == 2 ? accentStyle : normalStyle;
        NavWeatherBtn.Style = index == 3 ? accentStyle : normalStyle;
        NavSystemBtn.Style = index == 4 ? accentStyle : normalStyle;
    }

    private void OnNavAppearanceClick(object sender, RoutedEventArgs e) => SwitchTab(0);
    private void OnNavGridClick(object sender, RoutedEventArgs e) => SwitchTab(1);
    private void OnNavSidebarClick(object sender, RoutedEventArgs e) => SwitchTab(2);
    private void OnNavWeatherClick(object sender, RoutedEventArgs e) => SwitchTab(3);
    private void OnNavSystemClick(object sender, RoutedEventArgs e) => SwitchTab(4);

    private void UpdateSystemButtons()
    {
        var accentStyle = Application.Current?.TryFindResource("FluentAccentButtonStyle") as Style;
        var normalStyle = Application.Current?.TryFindResource("FluentButtonStyle") as Style;

        bool autoStart = _settingsService.Current.AutoStart;
        AutoStartToggleBtn.Content = autoStart ? "已开启" : "已关闭";
        AutoStartToggleBtn.Style = autoStart ? accentStyle : normalStyle;

        bool hideTray = _settingsService.Current.HideTrayIcon;
        HideTrayToggleBtn.Content = hideTray ? "已隐藏" : "显示中";
        HideTrayToggleBtn.Style = hideTray ? accentStyle : normalStyle;
        HideTrayHintText.Text = $"隐藏后仍可右键桌面组件，或按 {_settingsService.Current.Sidebar.Hotkey} 打开侧边栏进入设置";
    }

    private void OnToggleAutoStartClick(object sender, RoutedEventArgs e)
    {
        bool next = !_settingsService.Current.AutoStart;
        if (_startupService.SetEnabled(next))
        {
            _settingsService.Update(cfg => cfg.AutoStart = next);
            UpdateSystemButtons();
        }
    }

    private void OnToggleHideTrayClick(object sender, RoutedEventArgs e)
    {
        bool nextHide = !_settingsService.Current.HideTrayIcon;
        _settingsService.Update(cfg => cfg.HideTrayIcon = nextHide);
        _trayIconService.SetVisible(!nextHide);
        UpdateSystemButtons();
    }

    private void OnExitAppClick(object sender, RoutedEventArgs e)
    {
        Application.Current?.Shutdown(0);
    }

    private void OnThemeSystemClick(object sender, RoutedEventArgs e) => _themeService.SetPreference(ThemePreference.System);
    private void OnThemeLightClick(object sender, RoutedEventArgs e) => _themeService.SetPreference(ThemePreference.Light);
    private void OnThemeDarkClick(object sender, RoutedEventArgs e) => _themeService.SetPreference(ThemePreference.Dark);

    private void OnAccentSystemClick(object sender, RoutedEventArgs e) => _themeService.SetAccentPreference(AccentPreference.System);
    private void OnAccentBlueClick(object sender, RoutedEventArgs e) => _themeService.SetAccentPreference(AccentPreference.Blue);
    private void OnAccentPurpleClick(object sender, RoutedEventArgs e) => _themeService.SetAccentPreference(AccentPreference.Purple);
    private void OnAccentGreenClick(object sender, RoutedEventArgs e) => _themeService.SetAccentPreference(AccentPreference.Green);
    private void OnAccentOrangeClick(object sender, RoutedEventArgs e) => _themeService.SetAccentPreference(AccentPreference.Orange);
    private void OnAccentRoseClick(object sender, RoutedEventArgs e) => _themeService.SetAccentPreference(AccentPreference.Rose);

    private void OnOpacitySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || !IsLoaded) return;
        int val = (int)OpacitySlider.Value;
        OpacityValueText.Text = $"{val}%";
        _themeService.SetAcrylicOpacityPercent(val);
    }

    private void UpdateLockButtons(bool isLocked)
    {
        ToggleEditButton.Content = isLocked ? "开启编辑" : "锁定布局";
        LockHintText.Text = isLocked
            ? "当前已锁定，开启后可拖拽、缩放与吸附对齐"
            : "编辑模式已开启：可拖拽卡片、拖右下角缩放或移除";
    }

    private void UpdateSliderTexts()
    {
        ColumnsValueText.Text = $"{(int)ColumnsSlider.Value} 列";
        RowsValueText.Text = $"{(int)RowsSlider.Value} 行";
        GapValueText.Text = $"{(int)GapSlider.Value} px";
        MarginValueText.Text = $"{(int)MarginSlider.Value} px";
    }

    private void OnGridSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || !IsLoaded || string.IsNullOrEmpty(_selectedMonitorId)) return;

        var monitor = _monitorService.Monitors.FirstOrDefault(m =>
            string.Equals(m.StableId, _selectedMonitorId, StringComparison.OrdinalIgnoreCase));

        var previewGrid = new GridConfig
        {
            Columns = (int)ColumnsSlider.Value,
            Rows = (int)RowsSlider.Value,
            CellGap = (int)GapSlider.Value,
            ScreenMargin = (int)MarginSlider.Value
        };

        if (monitor != null)
        {
            var metrics = GridLayoutEngine.ComputeMetrics(monitor, previewGrid);
            _suppressEvents = true;
            RowsSlider.Maximum = Math.Max(1, metrics.MaxFittingRows);
            if (RowsSlider.Value > metrics.MaxFittingRows)
            {
                RowsSlider.Value = metrics.MaxFittingRows;
                previewGrid.Rows = metrics.MaxFittingRows;
            }
            RowsLabelText.Text = $"行数（当前屏幕最多 {metrics.MaxFittingRows} 行）";
            int cellDip = (int)Math.Round(metrics.CellSizePx / monitor.ScaleFactor);
            GridSquareInfoText.Text = $"单格正方形：{cellDip} × {cellDip} (逻辑像素)";
            _suppressEvents = false;
        }

        UpdateSliderTexts();
        _desktopManager.ApplyMonitorGridConfig(
            _selectedMonitorId,
            previewGrid.Columns,
            previewGrid.Rows,
            previewGrid.CellGap,
            previewGrid.ScreenMargin);
    }

    private void OnRealignClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_selectedMonitorId))
        {
            _desktopManager.RealignMonitor(_selectedMonitorId);
        }
    }

    private void OnResetGridClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_selectedMonitorId)) return;
        _desktopManager.ApplyMonitorGridConfig(_selectedMonitorId, 12, 6, 10, 16);
        LoadSelectedMonitorGrid();
    }

    private void OnToggleEditClick(object sender, RoutedEventArgs e)
    {
        _desktopManager.SetLocked(!_desktopManager.IsLocked);
    }

    private void OnOpenDesktopLibraryClick(object sender, RoutedEventArgs e)
    {
        OpenLibraryRequested?.Invoke(this, (LibraryTargetKind.Desktop, _selectedMonitorId));
    }

    private void OnOpenSidebarLibraryClick(object sender, RoutedEventArgs e)
    {
        OpenLibraryRequested?.Invoke(this, (LibraryTargetKind.Sidebar, null));
    }

    private void OnHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            return;
        }

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None)
        {
            HotkeyStatusText.Text = "请至少搭配一个修饰键（Ctrl / Alt / Shift / Win）。";
            return;
        }

        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());

        _pendingHotkeyText = string.Join("+", parts);
        HotkeyTextBox.Text = _pendingHotkeyText;
        HotkeyStatusText.Text = $"已捕获组合键 {_pendingHotkeyText}，点击“应用热键”生效。";
    }

    private void OnApplyHotkeyClick(object sender, RoutedEventArgs e)
    {
        string target = string.IsNullOrWhiteSpace(_pendingHotkeyText) ? HotkeyTextBox.Text : _pendingHotkeyText;
        if (_hotkeyService.TryRegister(target, out string err))
        {
            _settingsService.Update(cfg => cfg.Sidebar.Hotkey = _hotkeyService.CurrentHotkey);
            HotkeyTextBox.Text = _hotkeyService.CurrentHotkey;
            HotkeyStatusText.Text = $"快捷键已生效：{_hotkeyService.CurrentHotkey}";
            _sidebarWindow.RefreshConfiguredWidgets();
            UpdateSystemButtons();
        }
        else
        {
            HotkeyStatusText.Text = err;
        }
    }

    private void OnPreviewSidebarClick(object sender, RoutedEventArgs e)
    {
        _sidebarWindow.SlideInOnCursorMonitor();
    }

    private void LoadSidebarGridControls()
    {
        _suppressEvents = true;
        var sidebar = _settingsService.Current.Sidebar;
        SidebarWidthSlider.Value = Math.Clamp(sidebar.Width, 360, 460);
        SidebarColumnsSlider.Value = Math.Clamp(sidebar.Columns, 2, 4);
        SidebarGapSlider.Value = Math.Clamp(sidebar.CellGap, 4, 20);
        UpdateSidebarGridTexts();
        _suppressEvents = false;
    }

    private void UpdateSidebarGridTexts()
    {
        int w = (int)SidebarWidthSlider.Value;
        int cols = (int)SidebarColumnsSlider.Value;
        int gap = (int)SidebarGapSlider.Value;
        SidebarWidthValueText.Text = $"{w} px";
        SidebarColumnsValueText.Text = $"{cols} 列";
        SidebarGapValueText.Text = $"{gap} px";

        var metrics = GridLayoutEngine.ComputeSidebarMetrics(w - 34.0, cols, gap, 1);
        int cellDip = (int)Math.Round(metrics.CellSize);
        SidebarSquareInfoText.Text = $"单格正方形：{cellDip} × {cellDip} (逻辑像素)";
    }

    private void OnSidebarGridSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || !IsLoaded) return;
        int w = (int)SidebarWidthSlider.Value;
        int cols = (int)SidebarColumnsSlider.Value;
        int gap = (int)SidebarGapSlider.Value;
        UpdateSidebarGridTexts();

        _settingsService.Update(cfg => cfg.Sidebar.Width = w);
        _sidebarWindow.ApplyGridConfig(cols, gap);
    }

    private void OnEditSidebarGridClick(object sender, RoutedEventArgs e)
    {
        _sidebarWindow.SlideInInEditMode();
    }

    private void OnRealignSidebarGridClick(object sender, RoutedEventArgs e)
    {
        _sidebarWindow.RealignGrid();
    }

    private void OnResetSidebarGridClick(object sender, RoutedEventArgs e)
    {
        _suppressEvents = true;
        SidebarWidthSlider.Value = 380;
        SidebarColumnsSlider.Value = 2;
        SidebarGapSlider.Value = 10;
        UpdateSidebarGridTexts();
        _suppressEvents = false;

        _settingsService.Update(cfg => cfg.Sidebar.Width = 380);
        _sidebarWindow.ApplyGridConfig(2, 10);
    }

    private async void OnApplyCityClick(object sender, RoutedEventArgs e)
    {
        string query = CityTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            CityStatusText.Text = "请输入城市名称，或点击“自动定位”";
            return;
        }
        await ApplyCityQueryAsync(query);
    }

    private async void OnAutoCityClick(object sender, RoutedEventArgs e)
    {
        CityTextBox.Text = string.Empty;
        await ApplyCityQueryAsync("auto");
    }

    private async Task ApplyCityQueryAsync(string query)
    {
        ApplyCityButton.IsEnabled = false;
        AutoCityButton.IsEnabled = false;
        CityStatusText.Text = "正在解析默认城市并更新天气...";

        _settingsService.Update(cfg =>
        {
            cfg.Weather.CityQuery = query;
            cfg.Weather.Latitude = null;
            cfg.Weather.Longitude = null;
            cfg.Weather.ResolvedCityName = string.Empty;
        });

        bool ok = await _weatherDataSource.SetDefaultCityAndRefreshAsync(query);
        ApplyCityButton.IsEnabled = true;
        AutoCityButton.IsEnabled = true;

        var snap = _weatherDataSource.GetForCityKey(WeatherDataSource.DefaultCityKey);
        CityStatusText.Text = ok
            ? $"当前默认城市：{snap.CityName}"
            : "未能联网更新城市，请检查网络或稍后再试";
    }

    private void OnRefreshWeatherClick(object sender, RoutedEventArgs e)
    {
        _weatherDataSource.RefreshNow();
        CityStatusText.Text = "正在刷新天气数据...";
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
