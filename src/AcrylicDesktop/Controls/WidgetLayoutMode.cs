using System.Windows;

namespace AcrylicDesktop.Controls;

public enum WidgetLayoutMode
{
    Compact, // 1x1 square (~130x130)
    Wide,    // 2x1 / 3x1 / sidebar (~275x130 .. 450x150)
    Large    // 2x2 / 3x2 (~275x275+)
}

public static class WidgetResponsiveHelper
{
    public static WidgetLayoutMode Classify(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            return WidgetLayoutMode.Wide;
        }

        if (size.Width < 210 && size.Height < 200)
        {
            return WidgetLayoutMode.Compact;
        }

        if (size.Width >= 210 && size.Height >= 200)
        {
            return WidgetLayoutMode.Large;
        }

        return WidgetLayoutMode.Wide;
    }
}
