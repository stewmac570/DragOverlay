using System;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Media;

namespace CastleOverlayV2.Views
{
    /// <summary>
    /// Helpers for the old WinForms controls that pages still host in a WindowsFormsHost.
    /// Delete this file when the last hosted control is rebuilt in WPF.
    /// </summary>
    internal static class HostedControl
    {
        /// <summary>A host that fills its slot and shows one WinForms control.</summary>
        public static WindowsFormsHost Host(System.Windows.Forms.Control child) => new()
        {
            Child = child,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        /// <summary>WinForms pixels as WPF units for the screen the element is on.</summary>
        public static double ToDips(Visual visual, double pixels)
        {
            double scale = VisualTreeHelper.GetDpi(visual).DpiScaleX;
            return scale > 0 ? pixels / scale : pixels;
        }
    }

    /// <summary>Lets a WinForms form use a WPF window as its owner.</summary>
    internal sealed class Win32Owner : System.Windows.Forms.IWin32Window
    {
        public Win32Owner(Window window) => Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        public IntPtr Handle { get; }
    }
}
