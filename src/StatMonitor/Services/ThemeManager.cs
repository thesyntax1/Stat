using System.Windows;
using System.Windows.Media;

namespace StatMonitor.Services;

public static class ThemeManager
{
    public static void Apply(bool darkMode)
    {
        if (Application.Current is null)
        {
            return;
        }

        SetBrush("AppBackground", darkMode ? Rgb(15, 23, 42) : Rgb(244, 247, 251));
        SetBrush("PanelBackground", darkMode ? Rgb(23, 32, 51) : Rgb(255, 255, 255));
        SetBrush("SidebarBackground", darkMode ? Rgb(17, 24, 39) : Rgb(255, 255, 255));
        SetBrush("TextPrimary", darkMode ? Rgb(248, 250, 252) : Rgb(23, 32, 51));
        SetBrush("TextSecondary", darkMode ? Rgb(148, 163, 184) : Rgb(100, 116, 139));
        SetBrush("BorderBrush", darkMode ? Rgb(51, 65, 85) : Rgb(226, 232, 240));
        SetBrush("AccentBrush", darkMode ? Rgb(129, 140, 248) : Rgb(99, 91, 255));
        SetBrush("AccentSoftBrush", darkMode ? Rgb(49, 46, 129) : Rgb(238, 240, 255));
        SetBrush("SuccessBrush", darkMode ? Rgb(74, 222, 128) : Rgb(22, 163, 74));
        SetBrush("WarningBrush", darkMode ? Rgb(251, 191, 36) : Rgb(217, 119, 6));
        SetBrush("DangerBrush", darkMode ? Rgb(248, 113, 113) : Rgb(220, 38, 38));
        SetBrush("ChartGridBrush", darkMode ? Rgb(51, 65, 85) : Rgb(226, 232, 240));
    }

    private static Color Rgb(byte red, byte green, byte blue) => Color.FromRgb(red, green, blue);

    private static void SetBrush(string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Application.Current.Resources[key] = brush;
    }
}
