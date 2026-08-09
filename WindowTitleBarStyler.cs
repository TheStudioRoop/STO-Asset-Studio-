using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace STOAzerothStudio;

public static class WindowTitleBarStyler
{
    private const int UseImmersiveDarkMode = 20;
    private const int BorderColor = 34;
    private const int CaptionColor = 35;
    private const int TextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        nint windowHandle,
        int attribute,
        ref int value,
        int valueSize);

    public static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) => ApplyToHandle(window);
    }

    private static void ApplyToHandle(Window window)
    {
        try
        {
            nint handle = new WindowInteropHelper(window).Handle;
            if (handle == nint.Zero)
                return;

            StudioTheme theme = StudioThemeManager.Current;
            int enabled = 1;
            int caption = ToColorReference(theme switch
            {
                StudioTheme.Kdf => "#070101",
                StudioTheme.Romulan => "#000B09",
                _ => "#040408"
            });
            int border = ToColorReference(theme switch
            {
                StudioTheme.Kdf => "#FF5A17",
                StudioTheme.Romulan => "#00C9B8",
                _ => "#C77DFF"
            });
            int text = ToColorReference(theme switch
            {
                StudioTheme.Kdf => "#FFE5B5",
                StudioTheme.Romulan => "#DFFFF5",
                _ => "#FFFFFF"
            });

            SetAttribute(handle, UseImmersiveDarkMode, enabled);
            SetAttribute(handle, CaptionColor, caption);
            SetAttribute(handle, BorderColor, border);
            SetAttribute(handle, TextColor, text);
        }
        catch
        {
            // Older Windows versions can ignore custom title-bar colors safely.
        }
    }

    private static void SetAttribute(nint handle, int attribute, int value)
    {
        DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
    }

    private static int ToColorReference(string value)
    {
        Color color = (Color)ColorConverter.ConvertFromString(value);
        return color.R | (color.G << 8) | (color.B << 16);
    }
}
