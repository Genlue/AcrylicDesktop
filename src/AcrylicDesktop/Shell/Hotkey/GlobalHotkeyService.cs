using System.Windows.Input;
using System.Windows.Interop;
using AcrylicDesktop.Shell.Native;

namespace AcrylicDesktop.Shell.Hotkey;

/// <summary>
/// Registers and listens to a system-wide Win32 hotkey (default Alt+W) for toggling the sidebar.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0xAC01;

    private readonly HwndSource _messageWindow;
    private bool _isRegistered;
    private bool _disposed;

    public string CurrentHotkey { get; private set; } = string.Empty;

    public event EventHandler? HotkeyPressed;

    public GlobalHotkeyService()
    {
        var parameters = new HwndSourceParameters("AcrylicDesktopHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
    }

    public bool TryRegister(string hotkeyText, out string errorMessage)
    {
        if (!TryParseHotkey(hotkeyText, out uint modifiers, out uint vk, out string normalized))
        {
            errorMessage = "快捷键格式无效，请使用如 Alt+W 或 Ctrl+Shift+A 的组合。";
            return false;
        }

        Unregister();

        if (!Win32Interop.RegisterHotKey(_messageWindow.Handle, HotkeyId, modifiers | Win32Interop.MOD_NOREPEAT, vk))
        {
            errorMessage = $"快捷键 {normalized} 已被其他程序占用，请换一个组合。";
            return false;
        }

        _isRegistered = true;
        CurrentHotkey = normalized;
        errorMessage = string.Empty;
        return true;
    }

    public void Unregister()
    {
        if (_isRegistered)
        {
            Win32Interop.UnregisterHotKey(_messageWindow.Handle, HotkeyId);
            _isRegistered = false;
        }
    }

    public static bool TryParseHotkey(string input, out uint modifiers, out uint virtualKey, out string normalized)
    {
        modifiers = 0;
        virtualKey = 0;
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(input)) return false;

        var parts = input.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;

        var modNames = new List<string>();
        Key? keyPart = null;

        foreach (string part in parts)
        {
            string upper = part.ToUpperInvariant();
            switch (upper)
            {
                case "CTRL":
                case "CONTROL":
                    if ((modifiers & Win32Interop.MOD_CONTROL) == 0)
                    {
                        modifiers |= Win32Interop.MOD_CONTROL;
                        modNames.Add("Ctrl");
                    }
                    break;
                case "ALT":
                    if ((modifiers & Win32Interop.MOD_ALT) == 0)
                    {
                        modifiers |= Win32Interop.MOD_ALT;
                        modNames.Add("Alt");
                    }
                    break;
                case "SHIFT":
                    if ((modifiers & Win32Interop.MOD_SHIFT) == 0)
                    {
                        modifiers |= Win32Interop.MOD_SHIFT;
                        modNames.Add("Shift");
                    }
                    break;
                case "WIN":
                case "WINDOWS":
                    if ((modifiers & Win32Interop.MOD_WIN) == 0)
                    {
                        modifiers |= Win32Interop.MOD_WIN;
                        modNames.Add("Win");
                    }
                    break;
                default:
                    if (Enum.TryParse<Key>(part, ignoreCase: true, out var parsedKey) && parsedKey != Key.None)
                    {
                        keyPart = parsedKey;
                    }
                    else
                    {
                        return false;
                    }
                    break;
            }
        }

        if (modifiers == 0 || keyPart == null) return false;

        int vkInt = KeyInterop.VirtualKeyFromKey(keyPart.Value);
        if (vkInt <= 0) return false;

        virtualKey = (uint)vkInt;
        normalized = $"{string.Join("+", modNames)}+{keyPart.Value}";
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unregister();
        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
