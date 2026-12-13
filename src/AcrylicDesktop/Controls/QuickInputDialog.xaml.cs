using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AcrylicDesktop.Controls;

/// <summary>
/// Reusable Fluent Acrylic input dialog for widget quick edits (notes, countdowns).
/// </summary>
public partial class QuickInputDialog : Window
{
    public string PrimaryValue { get; private set; } = string.Empty;
    public DateTime? ParsedDate { get; private set; }
    public bool Accepted { get; private set; }

    public QuickInputDialog(
        string title,
        string prompt,
        string initialText = "",
        bool showDateInput = false,
        DateTime? initialDate = null)
    {
        InitializeComponent();
        DialogTitleText.Text = title;
        PromptText.Text = prompt;
        PrimaryInputBox.Text = initialText;

        if (showDateInput)
        {
            DateSection.Visibility = Visibility.Visible;
            DateInputBox.Text = (initialDate ?? DateTime.Now.AddDays(30)).ToString("yyyy-MM-dd");
        }

        Loaded += (_, _) =>
        {
            PrimaryInputBox.Focus();
            PrimaryInputBox.SelectAll();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        bool isDark = Application.Current?.TryFindResource("PrimaryTextBrush") is SolidColorBrush b && b.Color.R > 128;
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } ct)
        {
            ct.BackgroundColor = Colors.Transparent;
        }

        int darkMode = isDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));
        int corner = 2;
        DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));

        Color tint = isDark ? Color.FromArgb(0xB8, 0x1E, 0x1E, 0x24) : Color.FromArgb(0xB8, 0xFC, 0xFC, 0xFD);
        uint abgr = ((uint)tint.A << 24) | ((uint)tint.B << 16) | ((uint)tint.G << 8) | tint.R;
        var accent = new AccentPolicy { AccentState = 4, AccentFlags = 2, GradientColor = abgr };
        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = 19, SizeOfData = size, Data = ptr };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        PrimaryValue = PrimaryInputBox.Text.Trim();
        if (DateSection.Visibility == Visibility.Visible)
        {
            if (DateTime.TryParse(DateInputBox.Text.Trim(), out var dt))
            {
                ParsedDate = dt.Date;
            }
            else
            {
                DateInputBox.Focus();
                DateInputBox.SelectAll();
                return;
            }
        }
        Accepted = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Accepted = false;
        Close();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int AccentState; public int AccentFlags; public uint GradientColor; public int AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
}
