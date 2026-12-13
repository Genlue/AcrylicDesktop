using System.IO;
using System.Windows;
using AcrylicDesktop.DataSources.Calendar;
using AcrylicDesktop.DataSources.Clock;
using AcrylicDesktop.DataSources.Countdown;
using AcrylicDesktop.DataSources.Network;
using AcrylicDesktop.DataSources.Notes;
using AcrylicDesktop.DataSources.Status;
using AcrylicDesktop.DataSources.Telemetry;
using AcrylicDesktop.DataSources.FocusTimer;
using AcrylicDesktop.DataSources.Weather;
using AcrylicDesktop.Shell.Core;
using AcrylicDesktop.Shell.Desktop;
using AcrylicDesktop.Shell.Hotkey;
using AcrylicDesktop.Shell.Library;
using AcrylicDesktop.Shell.Settings;
using AcrylicDesktop.Shell.Sidebar;
using AcrylicDesktop.Shell.Tray;
using AcrylicDesktop.Widgets.Abstractions;
using AcrylicDesktop.Widgets.Calendar;
using AcrylicDesktop.Widgets.Clock;
using AcrylicDesktop.Widgets.Countdown;
using AcrylicDesktop.Widgets.FocusTimer;
using AcrylicDesktop.Widgets.Network;
using AcrylicDesktop.Widgets.Notes;
using AcrylicDesktop.Widgets.SystemMonitor;
using AcrylicDesktop.Widgets.SystemStatus;
using AcrylicDesktop.Widgets.Weather;

namespace AcrylicDesktop;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsService? _settingsService;
    private StartupService? _startupService;
    private ThemeService? _themeService;
    private MonitorService? _monitorService;
    private DesktopStatusDataSource? _statusDataSource;
    private ClockDataSource? _clockDataSource;
    private WeatherDataSource? _weatherDataSource;
    private CalendarDataSource? _calendarDataSource;
    private SystemMonitorDataSource? _systemMonitorDataSource;
    private NotesDataSource? _notesDataSource;
    private FocusTimerDataSource? _focusTimerDataSource;
    private CountdownDataSource? _countdownDataSource;
    private NetworkDataSource? _networkDataSource;
    private WidgetRegistry? _widgetRegistry;
    private WidgetDataProvider? _dataProvider;
    private GlobalHotkeyService? _hotkeyService;
    private SidebarWindow? _sidebarWindow;
    private TrayIconService? _trayIconService;
    private DesktopWindowManager? _desktopWindowManager;
    private SoftwareSettingsWindow? _settingsWindow;
    private WidgetLibraryWindow? _libraryWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Local\AcrylicDesktop_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            LogException(args.Exception);
            args.Handled = true;
        };

        _settingsService = new SettingsService();
        _startupService = new StartupService();
        if (_settingsService.IsFirstRun && _startupService.IsEnabled())
        {
            _settingsService.Update(cfg => cfg.AutoStart = true);
        }
        else
        {
            _startupService.SyncWithConfig(_settingsService.Current.AutoStart);
        }
        _themeService = new ThemeService(_settingsService);
        _monitorService = new MonitorService(Dispatcher);

        _statusDataSource = new DesktopStatusDataSource();
        _clockDataSource = new ClockDataSource();
        _calendarDataSource = new CalendarDataSource();
        _systemMonitorDataSource = new SystemMonitorDataSource();
        _notesDataSource = new NotesDataSource();
        _focusTimerDataSource = new FocusTimerDataSource();
        _countdownDataSource = new CountdownDataSource();
        _networkDataSource = new NetworkDataSource();
        _weatherDataSource = new WeatherDataSource(
            defaultOptionsProvider: () =>
            {
                var w = _settingsService.Current.Weather;
                return (w.CityQuery, w.Latitude, w.Longitude, w.ResolvedCityName, w.RefreshIntervalMinutes);
            },
            onDefaultLocationResolved: (city, lat, lon) =>
            {
                _settingsService.Update(cfg =>
                {
                    cfg.Weather.ResolvedCityName = city;
                    cfg.Weather.Latitude = lat;
                    cfg.Weather.Longitude = lon;
                });
            });

        _statusDataSource.Start();
        _clockDataSource.Start();
        _calendarDataSource.Start();
        _systemMonitorDataSource.Start();
        _notesDataSource.Start();
        _focusTimerDataSource.Start();
        _countdownDataSource.Start();
        _networkDataSource.Start();
        _weatherDataSource.Start();

        _dataProvider = new WidgetDataProvider();
        _dataProvider.Register(_statusDataSource);
        _dataProvider.Register(_clockDataSource);
        _dataProvider.Register(_calendarDataSource);
        _dataProvider.Register(_systemMonitorDataSource);
        _dataProvider.Register(_notesDataSource);
        _dataProvider.Register(_focusTimerDataSource);
        _dataProvider.Register(_countdownDataSource);
        _dataProvider.Register(_networkDataSource);
        _dataProvider.Register(_weatherDataSource);

        _widgetRegistry = new WidgetRegistry();
        _widgetRegistry.Register(new ClockWidgetDefinition());
        _widgetRegistry.Register(new WeatherWidgetDefinition());
        _widgetRegistry.Register(new CalendarWidgetDefinition());
        _widgetRegistry.Register(new CountdownWidgetDefinition());
        _widgetRegistry.Register(new NotesWidgetDefinition());
        _widgetRegistry.Register(new FocusTimerWidgetDefinition());
        _widgetRegistry.Register(new SystemMonitorWidgetDefinition());
        _widgetRegistry.Register(new NetworkWidgetDefinition());
        _widgetRegistry.Register(new SystemStatusWidgetDefinition());

        _desktopWindowManager = new DesktopWindowManager(
            _monitorService,
            _themeService,
            _settingsService,
            _statusDataSource,
            _weatherDataSource,
            _widgetRegistry,
            _dataProvider);

        _sidebarWindow = new SidebarWindow(
            _settingsService,
            _themeService,
            _monitorService,
            _widgetRegistry,
            _dataProvider);
        _sidebarWindow.OpenSoftwareSettingsRequested += (_, _) => OpenSoftwareSettings();
        _sidebarWindow.OpenWidgetLibraryRequested += (_, _) => OpenWidgetLibrary(LibraryTargetKind.Sidebar, null);

        _hotkeyService = new GlobalHotkeyService();
        if (!_hotkeyService.TryRegister(_settingsService.Current.Sidebar.Hotkey, out _))
        {
            _hotkeyService.TryRegister("Alt+W", out _);
        }
        _hotkeyService.HotkeyPressed += (_, _) => _sidebarWindow.Toggle();

        _trayIconService = new TrayIconService(
            isLockedProvider: () => _desktopWindowManager.IsLocked,
            initiallyVisible: !_settingsService.Current.HideTrayIcon);
        _trayIconService.OpenSidebarRequested += (_, _) => _sidebarWindow.Toggle();
        _trayIconService.LockModeToggleRequested += (_, nextLocked) => _desktopWindowManager.SetLocked(nextLocked);
        _trayIconService.OpenWidgetLibraryRequested += (_, _) => OpenWidgetLibrary(LibraryTargetKind.Desktop, null);
        _trayIconService.OpenSoftwareSettingsRequested += (_, _) => OpenSoftwareSettings();
        _trayIconService.ExitRequested += (_, _) => Shutdown(0);

        _desktopWindowManager.OpenSidebarRequested += (_, _) => _sidebarWindow.Toggle();
        _desktopWindowManager.OpenWidgetLibraryRequested += (_, monId) => OpenWidgetLibrary(LibraryTargetKind.Desktop, monId);
        _desktopWindowManager.OpenSoftwareSettingsRequested += (_, _) => OpenSoftwareSettings();
        _desktopWindowManager.ExitRequested += (_, _) => Shutdown(0);

        _desktopWindowManager.Initialize();
    }

    private void OpenWidgetLibrary(LibraryTargetKind target, string? monitorId)
    {
        if (_themeService == null ||
            _monitorService == null ||
            _widgetRegistry == null ||
            _dataProvider == null ||
            _desktopWindowManager == null ||
            _sidebarWindow == null)
        {
            return;
        }

        if (_libraryWindow is { IsVisible: true })
        {
            _libraryWindow.ConfigureTarget(target, monitorId);
            _libraryWindow.Activate();
            return;
        }

        _libraryWindow = new WidgetLibraryWindow(
            _themeService,
            _monitorService,
            _widgetRegistry,
            _dataProvider,
            _desktopWindowManager,
            _sidebarWindow,
            target,
            monitorId);
        _libraryWindow.Closed += (_, _) => _libraryWindow = null;
        _libraryWindow.Show();
        _libraryWindow.Activate();
    }

    private void OpenSoftwareSettings()
    {
        if (_settingsService == null ||
            _startupService == null ||
            _themeService == null ||
            _desktopWindowManager == null ||
            _monitorService == null ||
            _weatherDataSource == null ||
            _hotkeyService == null ||
            _sidebarWindow == null ||
            _trayIconService == null ||
            _widgetRegistry == null)
        {
            return;
        }

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SoftwareSettingsWindow(
            _settingsService,
            _startupService,
            _themeService,
            _desktopWindowManager,
            _monitorService,
            _weatherDataSource,
            _hotkeyService,
            _sidebarWindow,
            _trayIconService,
            _widgetRegistry);
        _settingsWindow.OpenLibraryRequested += (_, req) => OpenWidgetLibrary(req.Target, req.MonitorId);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _libraryWindow?.Close();
        _settingsWindow?.Close();
        _sidebarWindow?.Close();
        _hotkeyService?.Dispose();
        _desktopWindowManager?.Dispose();
        _trayIconService?.Dispose();
        _weatherDataSource?.Dispose();
        _networkDataSource?.Dispose();
        _countdownDataSource?.Dispose();
        _focusTimerDataSource?.Dispose();
        _notesDataSource?.Dispose();
        _systemMonitorDataSource?.Dispose();
        _calendarDataSource?.Dispose();
        _clockDataSource?.Dispose();
        _statusDataSource?.Dispose();
        _monitorService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void LogException(Exception ex)
    {
        try
        {
            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AcrylicDesktop");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}");
        }
        catch
        {
            // Ignore logging failures
        }
    }
}
