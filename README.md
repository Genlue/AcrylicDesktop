# AcrylicDesktop

A lightweight, PerMonitorV2 DPI-aware Windows 11 desktop widget & quick sidebar application built with C#, WPF (.NET 8), and native Win32/DWM Acrylic APIs.

## Features

- **Desktop Widget Layer**: Bottom-layer desktop residency (`Win + D` safe), per-monitor DPI adaptation, independent per-monitor square-cell grids, drag/resize snapping with collision avoidance, and lock mode.
- **Quick Sidebar (macOS Notification Center style)**: Global hotkey (`Alt + W` by default, customizable) slides an Acrylic widget sidebar from the right edge of the cursor's active monitor.
- **Widget Library & Shared DataSources**: Categorized, searchable Widget Gallery supporting multi-instance placement across Desktop and Sidebar while sharing background data services (`ClockDataSource`, `WeatherDataSource` via Open-Meteo, `CalendarDataSource`, `SystemMonitorDataSource`).
- **Windows 11 Fluent Design**: Native Acrylic translucency with user-adjustable opacity, Light/Dark theme auto-sync, system/custom accent colors, and `8px`/`4px` Fluent geometry.
