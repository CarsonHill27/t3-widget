using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace T3Widget;

/// <summary>Small building blocks both windows use.</summary>
internal static class Ui
{
    public static TextBlock Label(string text, Color color, double size = 13, double top = 0, double bottom = 0, bool wrap = false, FontWeight? weight = null) => new()
    {
        Text = text, Foreground = Paint(color), FontSize = size, Margin = new Thickness(0, top, 0, bottom),
        FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    public static SolidColorBrush Paint(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static void RoundCorners(IntPtr window)
    {
        const int cornerPreference = 33;
        var round = 2;
        DwmSetWindowAttribute(window, cornerPreference, ref round, sizeof(int));
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
