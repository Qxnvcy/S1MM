using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace S1MM.App;

/// <summary>Colours a window's Windows title bar to match the theme. Older Windows versions ignore what they can't do.</summary>
internal static class DarkTitleBar
{
    private const int DarkMode = 20;     // DWMWA_USE_IMMERSIVE_DARK_MODE
    private const int CaptionColor = 35; // DWMWA_CAPTION_COLOR (Windows 11), 0x00BBGGRR

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Apply(Window window) => window.SourceInitialized += (_, _) =>
    {
        var handle = new WindowInteropHelper(window).Handle;
        int on = 1, color = 0x000E110C; // the theme's background, #0C110E
        DwmSetWindowAttribute(handle, DarkMode, ref on, sizeof(int));
        DwmSetWindowAttribute(handle, CaptionColor, ref color, sizeof(int));
    };
}
