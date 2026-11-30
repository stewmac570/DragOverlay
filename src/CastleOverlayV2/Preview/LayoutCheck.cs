using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CastleOverlayV2.Preview;

// Finds controls that WPF has cut off: a field whose right border runs past
// its card, a button pushed outside the window. Anything inside a scrolling
// area is skipped, because scrolled content is meant to overflow.
public static class LayoutCheck
{
    // Stewart's 14 inch laptop: 1920 x 1080 at 150% scaling is 1280 x 720,
    // less a 48 high taskbar. Every window, title bar included, must fit.
    public const double LaptopWidth = 1280;
    public const double LaptopHeight = 672;

    public static string? TooBigForLaptop(Window w)
    {
        if (w.ActualWidth <= LaptopWidth + 0.5 && w.ActualHeight <= LaptopHeight + 0.5) return null;
        return $"window is {w.ActualWidth:0} x {w.ActualHeight:0}, bigger than the laptop's {LaptopWidth:0} x {LaptopHeight:0}";
    }

    public static List<string> FindClipped(FrameworkElement root)
    {
        var problems = new List<string>();
        Walk(root, root, problems);
        return problems;
    }

    static void Walk(DependencyObject node, FrameworkElement root, List<string> problems)
    {
        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement fe && fe.IsVisible && fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                // Report the outermost thing that is cut, not everything inside it.
                if (IsCut(fe, root, out string why))
                {
                    problems.Add($"{Describe(fe)}: {why}");
                    continue;
                }
                if (fe is TextBlock tb && TextCutShort(tb, out string short_))
                    problems.Add($"{Describe(fe)}: {short_}");
            }
            // Content inside a scroller, or inside a control's own template,
            // is allowed to overflow, so do not look further down.
            if (child is ScrollContentPresenter || child is TextBoxBase || child is Popup) continue;
            Walk(child, root, problems);
        }
    }

    // A one-line text that is wider than the space it was given: WPF cuts it
    // short with "..." or just stops drawing it. Wrapped text is fine.
    static bool TextCutShort(TextBlock tb, out string why)
    {
        why = "";
        if (tb.TextWrapping != TextWrapping.NoWrap || string.IsNullOrEmpty(tb.Text)) return false;
        var ft = new FormattedText(tb.Text, System.Globalization.CultureInfo.CurrentUICulture,
            tb.FlowDirection, new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch),
            tb.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(tb).PixelsPerDip);
        double room = tb.ActualWidth - tb.Padding.Left - tb.Padding.Right;
        if (ft.WidthIncludingTrailingWhitespace <= room + 1) return false;
        why = $"text cut short: needs {ft.WidthIncludingTrailingWhitespace:0} wide, has {room:0}";
        return true;
    }

    // Checks a resizable window at the sizes a user will really see it: the
    // laptop screen and its own minimum size. A window that fits at full size
    // can still squeeze or cut words when it is made smaller.
    public static List<string> CheckAtSizes(Window w)
    {
        var problems = new List<string>();
        if (w.ResizeMode is ResizeMode.NoResize or ResizeMode.CanMinimize) return problems;
        var sizes = new List<(double W, double H, string Name)> { (LaptopWidth, LaptopHeight, "laptop size") };
        if (w.MinWidth > 0 || w.MinHeight > 0)
            sizes.Add((Math.Max(w.MinWidth, 200), Math.Max(w.MinHeight, 200), "its smallest size"));
        double oldW = w.Width, oldH = w.Height;
        var oldSize = w.SizeToContent;
        foreach (var (width, height, name) in sizes)
        {
            w.SizeToContent = SizeToContent.Manual;
            w.Width = width;
            w.Height = height;
            w.UpdateLayout();
            // Grids and data grids finish resizing on a later pass: let it run before measuring.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            w.UpdateLayout();
            foreach (var p in FindClipped((FrameworkElement)w.Content))
                problems.Add($"at {name} ({width:0} x {height:0}): {p}");
        }
        w.Width = oldW;
        w.Height = oldH;
        w.SizeToContent = oldSize;
        w.UpdateLayout();
        return problems;
    }

    static bool IsCut(FrameworkElement fe, FrameworkElement root, out string why)
    {
        why = "";
        // WPF clips an element to its layout slot when it does not fit.
        var clip = LayoutInformation.GetLayoutClip(fe);
        if (clip != null && !clip.IsEmpty())
        {
            var b = clip.Bounds;
            if (b.Width + 0.5 < fe.ActualWidth || b.Height + 0.5 < fe.ActualHeight)
            {
                why = $"cut to {b.Width:0} x {b.Height:0}, needs {fe.ActualWidth:0} x {fe.ActualHeight:0}";
                return true;
            }
        }
        // And anything that runs past the edge of the window.
        try
        {
            var r = fe.TransformToAncestor(root).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
            if (r.Right > root.ActualWidth + 0.5 || r.Bottom > root.ActualHeight + 0.5)
            {
                why = $"runs past the window edge (right {r.Right:0} of {root.ActualWidth:0}, bottom {r.Bottom:0} of {root.ActualHeight:0})";
                return true;
            }
        }
        catch (InvalidOperationException)
        {
        }
        return false;
    }

    static string Describe(FrameworkElement fe)
    {
        string name = fe.GetType().Name;
        string text = fe switch
        {
            TextBlock t => t.Text,
            ContentControl c when c.Content is string s => s,
            TextBox t => t.Text,
            _ => "",
        };
        if (text.Length > 30) text = text[..30] + "...";
        return text.Length > 0 ? $"{name} \"{text}\"" : name;
    }
}
