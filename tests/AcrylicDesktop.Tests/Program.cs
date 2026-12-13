using System.IO;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AcrylicDesktop.Controls;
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
using AcrylicDesktop.Shell.Grid;
using AcrylicDesktop.Shell.Hotkey;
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

_ = PackUriHelper.UriSchemePack;

int passed = 0;
int failed = 0;

void Assert(bool condition, string name)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    else
    {
        failed++;
        Console.Error.WriteLine($"[FAIL] {name}");
    }
}

// 1. SettingsService persistence round-trip
string tempDir = Path.Combine(Path.GetTempPath(), "AcrylicDesktopTests_" + Guid.NewGuid().ToString("N"));
string tempConfigPath = Path.Combine(tempDir, "config.json");
try
{
    var s1 = new SettingsService(tempConfigPath);
    Assert(File.Exists(tempConfigPath), "SettingsService creates default config.json");
    Assert(s1.Current.Theme == ThemePreference.System, "Default theme is System");
    Assert(s1.Current.IsLocked, "Default IsLocked is true");

    s1.Update(cfg =>
    {
        cfg.Theme = ThemePreference.Dark;
        cfg.AutoStart = true;
        cfg.HideTrayIcon = true;
        cfg.Grid.Columns = 10;
        cfg.Weather.CityQuery = "Shanghai";
    });

    var s2 = new SettingsService(tempConfigPath);
    Assert(s2.Current.Theme == ThemePreference.Dark, "SettingsService persists Theme");
    Assert(s2.Current.AutoStart && s2.Current.HideTrayIcon, "SettingsService persists AutoStart and HideTrayIcon");
    Assert(s2.Current.Grid.Columns == 10, "SettingsService persists Grid.Columns");
    Assert(s2.Current.Weather.CityQuery == "Shanghai", "SettingsService persists Weather.CityQuery");
    Assert(s2.Current.Sidebar.Widgets.Count >= 2, "SettingsService migrates/seeds Sidebar.Widgets instances");

    // StartupService isolated test registry entry
    string testRunName = "AcrylicDesktop_Test_" + Guid.NewGuid().ToString("N");
    var startup = new StartupService(testRunName, @"C:\Program Files\AcrylicDesktop\AcrylicDesktop.exe");
    try
    {
        Assert(!startup.IsEnabled(), "StartupService initially disabled for test key");
        Assert(startup.SetEnabled(true) && startup.IsEnabled(), "StartupService enables HKCU Run entry");
        Assert(startup.SetEnabled(false) && !startup.IsEnabled(), "StartupService removes HKCU Run entry");
    }
    finally
    {
        startup.SetEnabled(false);
    }
}
finally
{
    if (Directory.Exists(tempDir))
    {
        Directory.Delete(tempDir, recursive: true);
    }
}

// 2. Theme resolution and live dictionary color inversion
Assert(ThemeService.ResolveIsDark(ThemePreference.Dark) == true, "ResolveIsDark(Dark) returns true");
Assert(ThemeService.ResolveIsDark(ThemePreference.Light) == false, "ResolveIsDark(Light) returns false");

var testResources = new ResourceDictionary();
Exception? staEx = null;
var staThread = new Thread(() =>
{
    try
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        ThemeService.ApplyThemeDictionary(testResources, isDark: true);
    }
    catch (Exception ex)
    {
        staEx = ex;
    }
});
staThread.SetApartmentState(ApartmentState.STA);
staThread.Start();
staThread.Join();
if (staEx != null) throw staEx;

var darkText = ((SolidColorBrush)testResources["PrimaryTextBrush"]).Color;
var darkMuted = ((SolidColorBrush)testResources["MutedTextBrush"]).Color;
Assert(darkText.R > 200 && darkText.G > 200 && darkText.B > 200, "Dark theme uses light text");
Assert(darkMuted.A >= 210 && darkMuted.R >= 210, "Dark theme secondary/muted text stays crisp white");

ThemeService.ApplyThemeDictionary(testResources, isDark: false);
ThemeService.ApplyDynamicOverrides(testResources, isDark: false, AccentPreference.Blue, opacityPercent: 30);
var lightText = ((SolidColorBrush)testResources["PrimaryTextBrush"]).Color;
var lightMuted = ((SolidColorBrush)testResources["MutedTextBrush"]).Color;
var lightCardLowOpacity = ((SolidColorBrush)testResources["CardTintBrush"]).Color;
var accentHover = ((SolidColorBrush)testResources["AccentHoverBrush"]).Color;
var accentFg = ((SolidColorBrush)testResources["AccentForegroundBrush"]).Color;
Assert(lightText.R < 50 && lightText.G < 50 && lightText.B < 50, "Light theme uses dark text (inverted cleanly)");
Assert(lightMuted.A >= 210 && lightMuted.R <= 50, "Light theme secondary/muted text stays crisp dark ink");
Assert(lightCardLowOpacity.R == 255 && lightCardLowOpacity.A < 60, "Low opacity setting reduces Light CardTint alpha");
Assert(accentHover.R < 100 && accentFg == Colors.White, "Light blue accent hover remains saturated blue with white text");
Assert(testResources.MergedDictionaries.Count == 1, "No duplicate theme dictionaries remain after switching");

ThemeService.ApplyDynamicOverrides(testResources, isDark: false, AccentPreference.Blue, opacityPercent: 90);
var lightCardHighOpacity = ((SolidColorBrush)testResources["CardTintBrush"]).Color;
Assert(lightCardHighOpacity.A > lightCardLowOpacity.A, "Higher opacity setting increases CardTint alpha");

// Instantaneous propagation to top-level dictionary keys on theme toggle
ThemeService.ApplyThemeDictionary(testResources, isDark: true);
ThemeService.ApplyDynamicOverrides(testResources, isDark: true, AccentPreference.Blue, opacityPercent: 52);
var syncedDarkPrimary = ((SolidColorBrush)testResources["PrimaryTextBrush"]).Color;
ThemeService.ApplyThemeDictionary(testResources, isDark: false);
ThemeService.ApplyDynamicOverrides(testResources, isDark: false, AccentPreference.Blue, opacityPercent: 52);
var syncedLightPrimary = ((SolidColorBrush)testResources["PrimaryTextBrush"]).Color;
Assert(syncedDarkPrimary.R > 200 && syncedLightPrimary.R < 50, "Theme toggle updates rootResources brushes synchronously");

Assert(WeatherDataSource.NormalizeKey(null) == WeatherDataSource.DefaultCityKey, "Null custom city maps to global default key");
Assert(WeatherDataSource.NormalizeKey("上海") == "city:上海", "Custom city maps to isolated city key");

// 3. ClockDataSource, CalendarDataSource, SystemMonitorDataSource & Responsive Helper
var sampleTime = new DateTime(2026, 12, 13, 9, 5, 42);
var clockSnap = ClockDataSource.CaptureNow(sampleTime);
Assert(clockSnap.TimeMain == "09:05" && clockSnap.Seconds == "42", "ClockDataSource formats time and seconds");
Assert(clockSnap.DateText == "2026年12月13日" && clockSnap.WeekdayText == "星期日", "ClockDataSource formats Chinese date and weekday");
Assert(clockSnap.PeriodText == "上午" && clockSnap.DayProgress > 0.3 && clockSnap.DayProgress < 0.45, "ClockDataSource computes period and day progress");

var calSnap = CalendarDataSource.CaptureNow(sampleTime);
Assert(calSnap.MonthCells.Count == 42 && calSnap.MonthCells.Count(c => c.IsToday) == 1, "CalendarDataSource builds 42-cell month grid with 1 today cell");
Assert(calSnap.Day == 13 && calSnap.MonthTitle == "2026年12月", "CalendarDataSource captures month title and day");

var sysMon = new SystemMonitorDataSource();
sysMon.RefreshNow();
Assert(sysMon.Current.MemoryTotalGb > 0 && sysMon.Current.MemoryPercent > 0, "SystemMonitorDataSource reads live physical memory");

Assert(WidgetResponsiveHelper.Classify(new Size(140, 140)) == WidgetLayoutMode.Compact, "1x1 classifies as Compact");
Assert(WidgetResponsiveHelper.Classify(new Size(290, 140)) == WidgetLayoutMode.Wide, "2x1 classifies as Wide");
Assert(WidgetResponsiveHelper.Classify(new Size(290, 290)) == WidgetLayoutMode.Large, "2x2 classifies as Large");

// 4. WeatherDataSource WMO mapping
var (clearTxt, clearKind) = WeatherDataSource.MapWmoCode(0);
var (rainTxt, rainKind) = WeatherDataSource.MapWmoCode(63);
Assert(clearTxt == "晴" && clearKind == WeatherConditionKind.Clear, "WeatherDataSource maps WMO 0 to Clear");
Assert(rainTxt == "雨" && rainKind == WeatherConditionKind.Rain, "WeatherDataSource maps WMO 63 to Rain");

// 5. Batch 2 DataSources & full WidgetRegistry catalog
string notesPath = Path.Combine(Path.GetTempPath(), "AcrylicNotesTest_" + Guid.NewGuid().ToString("N") + ".json");
string cdPath = Path.Combine(Path.GetTempPath(), "AcrylicCdTest_" + Guid.NewGuid().ToString("N") + ".json");
try
{
    var notes = new NotesDataSource(notesPath);
    int initialCount = notes.Current.Items.Count;
    notes.AddNote("测试待办");
    Assert(notes.Current.Items.Count == initialCount + 1, "NotesDataSource adds note");
    var firstId = notes.Current.Items[0].Id;
    notes.ToggleDone(firstId);
    Assert(notes.Current.Items[0].IsDone, "NotesDataSource toggles completion");
    notes.ClearCompleted();
    Assert(notes.Current.Items.Count == initialCount, "NotesDataSource clears completed notes");

    var cd = new CountdownDataSource(cdPath);
    cd.UpdateTarget("测试日", new DateTime(2026, 12, 20));
    var cdSnap = CountdownDataSource.ComputeSnapshot(new CountdownConfigModel { Title = "测试日", TargetDate = new DateTime(2026, 12, 20) }, new DateTime(2026, 12, 13));
    Assert(cdSnap.DaysRemaining == 7 && !cdSnap.IsPast, "CountdownDataSource computes remaining days");
}
finally
{
    if (File.Exists(notesPath)) File.Delete(notesPath);
    if (File.Exists(cdPath)) File.Delete(cdPath);
}

var timer = new FocusTimerDataSource();
timer.SetFocusMinutes(15);
Assert(timer.Current.FormattedTime == "15:00" && !timer.Current.IsRunning, "FocusTimerDataSource sets custom focus duration");
timer.ToggleStartPause();
Assert(timer.Current.IsRunning, "FocusTimerDataSource starts timer");

Assert(NetworkDataSource.FormatRate(1536) == "1.5 KB/s", "NetworkDataSource formats KB/s");
Assert(NetworkDataSource.FormatRate(2.5 * 1024 * 1024) == "2.5 MB/s", "NetworkDataSource formats MB/s");

var registry = new WidgetRegistry();
registry.Register(new ClockWidgetDefinition());
registry.Register(new WeatherWidgetDefinition());
registry.Register(new CalendarWidgetDefinition());
registry.Register(new CountdownWidgetDefinition());
registry.Register(new NotesWidgetDefinition());
registry.Register(new FocusTimerWidgetDefinition());
registry.Register(new SystemMonitorWidgetDefinition());
registry.Register(new NetworkWidgetDefinition());
registry.Register(new SystemStatusWidgetDefinition());
Assert(registry.All.Count == 9, "WidgetRegistry holds all 9 registered widgets");
Assert(registry.Query("网速", null).Count == 1 && registry.Query(null, "效率与生活").Count == 2,
    "WidgetRegistry filters Batch 2 widgets by query and category");

// 6. GridLayoutEngine snapping, collision avoidance & grid resize realign
var primaryMonitor = new MonitorInfoModel
{
    StableId = "MON1",
    DeviceName = @"\\.\DISPLAY1",
    FriendlyName = "Primary",
    IsPrimary = true,
    Bounds = new PixelRect(0, 0, 2560, 1440),
    WorkArea = new PixelRect(0, 0, 2560, 1380),
    DpiX = 120,
    DpiY = 120
};

var gridCfg = new GridConfig { Columns = 12, Rows = 6, CellGap = 12, ScreenMargin = 24 };
var singleCell = GridLayoutEngine.GetCellBoundsPhysical(primaryMonitor, gridCfg, 0, 0, 1, 1);
Assert(Math.Abs(singleCell.Width - singleCell.Height) <= 1, $"1x1 grid cell is square ({singleCell.Width}x{singleCell.Height})");

var metrics = GridLayoutEngine.ComputeMetrics(primaryMonitor, gridCfg);
Assert(metrics.MaxFittingRows >= 1 && metrics.Rows <= metrics.MaxFittingRows,
    $"Effective rows ({metrics.Rows}) fits vertically within WorkArea (max {metrics.MaxFittingRows})");

var c0 = GridLayoutEngine.GetCellBoundsPhysical(primaryMonitor, gridCfg, 0, 0, 2, 1);
var cLast = GridLayoutEngine.GetCellBoundsPhysical(primaryMonitor, gridCfg, 10, metrics.Rows - 1, 2, 1);
Assert(c0.Left >= primaryMonitor.WorkArea.Left && c0.Top >= primaryMonitor.WorkArea.Top, "Top-left grid cell respects margin");
Assert(cLast.Right <= primaryMonitor.WorkArea.Right && cLast.Bottom <= primaryMonitor.WorkArea.Bottom, "Bottom-right grid cell stays inside WorkArea");

var (snappedC, snappedR) = GridLayoutEngine.SnapDragToGrid(primaryMonitor, gridCfg, cLast.Left + 5, cLast.Top - 5, 2, 1);
Assert(snappedC == 10 && snappedR == metrics.Rows - 1, "SnapDragToGrid snaps back to nearest grid cell");

// GlobalHotkeyService parsing
Assert(GlobalHotkeyService.TryParseHotkey("Alt+W", out _, out _, out string norm1) && norm1 == "Alt+W",
    "TryParseHotkey parses Alt+W");
Assert(GlobalHotkeyService.TryParseHotkey("ctrl + shift + Space", out _, out _, out string norm2) && norm2 == "Ctrl+Shift+Space",
    "TryParseHotkey normalizes Ctrl+Shift+Space");
Assert(!GlobalHotkeyService.TryParseHotkey("W", out _, out _, out _),
    "TryParseHotkey rejects key without modifier");

var existingWidgets = new List<WidgetPlacementConfig>
{
    new() { Id = "w1", WidgetType = "clock", Column = 10, Row = 0, ColumnSpan = 2, RowSpan = 1 }
};
var resolvedSlot = GridLayoutEngine.FindNearestAvailableSlot(gridCfg, 10, 0, 2, 1, existingWidgets);
Assert(!GridLayoutEngine.Overlaps(resolvedSlot.Column, resolvedSlot.Row, resolvedSlot.ColumnSpan, resolvedSlot.RowSpan, 10, 0, 2, 1),
    "FindNearestAvailableSlot avoids overlapping occupied cells");

var shrinkWidgets = new List<WidgetPlacementConfig>
{
    new() { Id = "a", WidgetType = "clock", Column = 10, Row = 6, ColumnSpan = 2, RowSpan = 2 },
    new() { Id = "b", WidgetType = "weather", Column = 10, Row = 4, ColumnSpan = 2, RowSpan = 2 }
};
var smallerGrid = new GridConfig { Columns = 6, Rows = 4, CellGap = 12, ScreenMargin = 24 };
GridLayoutEngine.RealignWidgetsToGrid(smallerGrid, shrinkWidgets);
Assert(shrinkWidgets.All(w => w.Column + w.ColumnSpan <= 6 && w.Row + w.RowSpan <= 4),
    "RealignWidgetsToGrid clamps widgets inside smaller grid");
Assert(!GridLayoutEngine.Overlaps(
    shrinkWidgets[0].Column, shrinkWidgets[0].Row, shrinkWidgets[0].ColumnSpan, shrinkWidgets[0].RowSpan,
    shrinkWidgets[1].Column, shrinkWidgets[1].Row, shrinkWidgets[1].ColumnSpan, shrinkWidgets[1].RowSpan),
    "RealignWidgetsToGrid prevents widget overlap after grid resize");

// 6b. Sidebar GridLayoutEngine & legacy Sidebar migration
var sbMetrics = GridLayoutEngine.ComputeSidebarMetrics(346, columns: 2, cellGapDip: 10, widgetBottomRow: 2, minVisibleRows: 5);
var sb1x1 = GridLayoutEngine.GetSidebarCellBoundsDip(sbMetrics, 0, 0, 1, 1);
var sb2x1 = GridLayoutEngine.GetSidebarCellBoundsDip(sbMetrics, 0, 1, 2, 1);
Assert(Math.Abs(sb1x1.Width - sb1x1.Height) < 0.01 && Math.Abs(sb1x1.Width - 168) < 0.01,
    $"Sidebar 1x1 cell is square ({sb1x1.Width:F0}x{sb1x1.Height:F0})");
Assert(Math.Abs(sb2x1.Width - 346) < 0.01 && sbMetrics.Rows == 5,
    $"Sidebar 2x1 spans full usable width ({sb2x1.Width:F0}) with min visible rows");

var (sbCol, sbRow) = GridLayoutEngine.SnapSidebarDragToGrid(sbMetrics, sb1x1.Width + 12, 4, 1, 1);
Assert(sbCol == 1 && sbRow == 0, "SnapSidebarDragToGrid snaps into second column");
var (sbSpanC, sbSpanR) = GridLayoutEngine.SnapSidebarResizeToGrid(sbMetrics, 0, 340, 340);
Assert(sbSpanC == 2 && sbSpanR == 2, "SnapSidebarResizeToGrid snaps 2x2 correctly");

var sbItems = new List<SidebarWidgetItemConfig>
{
    new() { Id = "s1", WidgetType = "clock", Column = 0, Row = 0, ColumnSpan = 1, RowSpan = 1 },
    new() { Id = "s2", WidgetType = "weather", Column = 0, Row = 0, ColumnSpan = 1, RowSpan = 1 }
};
GridLayoutEngine.RealignSidebarWidgets(2, sbItems);
Assert(sbItems[0].Column == 0 && sbItems[0].Row == 0 && sbItems[1].Column == 1 && sbItems[1].Row == 0,
    "RealignSidebarWidgets places two 1x1 cards side-by-side without overlap");

// Legacy sidebar config migration without row/column fields
string legacyDir = Path.Combine(Path.GetTempPath(), "AcrylicLegacySidebar_" + Guid.NewGuid().ToString("N"));
string legacyPath = Path.Combine(legacyDir, "config.json");
try
{
    Directory.CreateDirectory(legacyDir);
    File.WriteAllText(legacyPath, """
    {
      "sidebar": {
        "hotkey": "Alt+W",
        "width": 380,
        "widgets": [
          { "id": "a", "widgetType": "clock", "heightDip": 136 },
          { "id": "b", "widgetType": "weather", "heightDip": 200 }
        ]
      }
    }
    """);
    var migrated = new SettingsService(legacyPath);
    var mw = migrated.Current.Sidebar.Widgets;
    Assert(mw.Count == 2 && !GridLayoutEngine.Overlaps(mw[0].Column, mw[0].Row, mw[0].ColumnSpan, mw[0].RowSpan, mw[1].Column, mw[1].Row, mw[1].ColumnSpan, mw[1].RowSpan)
           && mw[1].RowSpan == 2,
        "SettingsService migrates legacy Sidebar widgets onto non-overlapping grid rows");
}
finally
{
    if (Directory.Exists(legacyDir)) Directory.Delete(legacyDir, recursive: true);
}

// 7. Live monitor enumeration via Win32
var monitors = MonitorService.EnumerateMonitors();
Assert(monitors.Count >= 1, $"EnumerateMonitors returns at least 1 monitor (found {monitors.Count})");
Assert(monitors.All(m => m.DpiX >= 96 && m.Bounds.Width > 0 && !string.IsNullOrWhiteSpace(m.StableId)),
    "All enumerated monitors have valid DPI, bounds, and StableId");

Console.WriteLine($"Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
