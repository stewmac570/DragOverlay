using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace StewMac.Theme;

// Paints the Windows title bar to match the theme: dark or light mode, and
// the header band's own colours, so Windows never shows its accent colour
// or a blue-tinted title bar above the header. Call it again after
// switching mode. Never throws.
public static class DarkTitleBar
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_CAPTION_COLOR = 35;
    const int DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Apply(Window w, bool dark)
    {
        try
        {
            var helper = new WindowInteropHelper(w);
            if (helper.Handle != IntPtr.Zero)
            {
                Set(helper.Handle, dark);
                return;
            }
            // No handle yet: set it when the window gets one.
            w.SourceInitialized += (_, _) => Set(new WindowInteropHelper(w).Handle, dark);
        }
        catch
        {
        }
    }

    static void Set(IntPtr handle, bool dark)
    {
        try
        {
            if (handle == IntPtr.Zero) return;
            int v = dark ? 1 : 0;
            DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, sizeof(int));
            // Caption, caption text and border colours need Windows 11. Older
            // Windows ignores them and keeps the plain light or dark bar.
            SetColour(handle, DWMWA_CAPTION_COLOR, "CardBackgroundColor");
            SetColour(handle, DWMWA_TEXT_COLOR, "TextPrimaryColor");
            SetColour(handle, DWMWA_BORDER_COLOR, "DividerColor");
        }
        catch
        {
        }
    }

    static void SetColour(IntPtr handle, int attr, string key)
    {
        if (Application.Current?.TryFindResource(key) is not Color c) return;
        int colorRef = c.R | (c.G << 8) | (c.B << 16); // COLORREF is 0x00BBGGRR
        DwmSetWindowAttribute(handle, attr, ref colorRef, sizeof(int));
    }
}
