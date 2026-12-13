using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace AcrylicDesktop.Shell.Core;

/// <summary>
/// Manages Windows per-user Run-on-Startup registration under HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
/// </summary>
public sealed class StartupService
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _valueName;
    private readonly string _executablePath;

    public StartupService(string valueName = "AcrylicDesktop", string? executablePath = null)
    {
        _valueName = string.IsNullOrWhiteSpace(valueName) ? "AcrylicDesktop" : valueName;
        _executablePath = executablePath ?? ResolveExecutablePath();
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: false);
            return key?.GetValue(_valueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: true)
                         ?? Registry.CurrentUser.CreateSubKey(RunSubKey, writable: true);
            if (key == null) return false;

            if (enabled)
            {
                key.SetValue(_valueName, $"\"{_executablePath}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(_valueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void SyncWithConfig(bool shouldEnable)
    {
        if (shouldEnable)
        {
            SetEnabled(true);
        }
        else if (IsEnabled())
        {
            SetEnabled(false);
        }
    }

    private static string ResolveExecutablePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
        {
            return processPath;
        }

        string? mainModule = Process.GetCurrentProcess().MainModule?.FileName;
        if (!string.IsNullOrWhiteSpace(mainModule) && File.Exists(mainModule))
        {
            return mainModule;
        }

        return Path.Combine(AppContext.BaseDirectory, "AcrylicDesktop.exe");
    }
}
