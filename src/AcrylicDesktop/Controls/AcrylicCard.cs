using System.Windows;
using System.Windows.Controls;

namespace AcrylicDesktop.Controls;

/// <summary>
/// Reusable Fluent Design card container with 8px corners, 1px subtle border, and theme-aware tint.
/// Contains no business data or domain logic.
/// </summary>
public class AcrylicCard : ContentControl
{
    public AcrylicCard()
    {
        SetResourceReference(StyleProperty, typeof(AcrylicCard));
        Padding = new Thickness(12, 10, 12, 10);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
    }
}
