using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CastleOverlayV2.Preview;

// Puts keyboard focus on every control a user can tab to, one at a time, and
// checks its look changes: a focus border must show. A control that looks
// the same focused and unfocused is reported. The window sits off screen;
// it has to be active to take keyboard focus, so whatever window was in
// front is put back afterwards.
public static class FocusCheck
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, int f, int e);

    public static List<string> Run(Window w, string pictureFolder, string prefix)
    {
        var problems = new List<string>();
        var previous = GetForegroundWindow();
        try
        {
            w.Activate();
            Flush();
            var root = (FrameworkElement)w.Content;
            int n = 0;
            foreach (var c in Targets(root))
            {
                Keyboard.ClearFocus();
                Flush();
                // A control scrolled out of view is brought in first, so its focus border can be seen.
                c.BringIntoView();
                Flush();
                var before = Snap(root, c);
                Keyboard.Focus(c);
                Flush();
                if (!c.IsKeyboardFocused)
                {
                    // The off screen window can be slow to become active: ask once more.
                    w.Activate();
                    Flush();
                    Keyboard.Focus(c);
                    Flush();
                }
                if (!c.IsKeyboardFocused)
                {
                    problems.Add($"{prefix}{Name(c)}: could not take keyboard focus");
                    continue;
                }
                var after = Snap(root, c);
                if (Same(before, after))
                    problems.Add($"{prefix}{Name(c)}: no focus border shows");
                Save(after, Path.Combine(pictureFolder, $"{prefix}{n++:00}.png"));
            }
        }
        finally
        {
            // Give the front window back. Alt is pressed so Windows allows it.
            keybd_event(0x12, 0, 0, 0);
            SetForegroundWindow(previous);
            keybd_event(0x12, 0, 2, 0);
        }
        return problems;
    }

    // Controls a user tabs to, not the parts inside another control. A tree
    // takes focus on its items, and shows it by the selected row's tint.
    static IEnumerable<Control> Targets(DependencyObject node)
    {
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Control c && c.TemplatedParent == null && c.Focusable && c.IsTabStop
                && c.IsEnabled && c.IsVisible && c is not ScrollViewer && c is not ListBoxItem
                && c is not TreeView && c is not TreeViewItem && c is not DataGridCell && c is not ContentControl { Content: null } )
            {
                yield return c;
                if (c is TextBoxBase || c is ComboBox || c is ButtonBase) continue;
            }
            foreach (var d in Targets(child)) yield return d;
        }
    }

    static byte[] Snap(FrameworkElement root, Control c)
    {
        var r = c.TransformToAncestor(root).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
        r.Inflate(3, 3);
        r.Intersect(new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        if (r.IsEmpty || r.Width < 1 || r.Height < 1) r = new Rect(0, 0, 1, 1); // not on screen: nothing to compare
        var full = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        full.Render(root);
        var crop = new CroppedBitmap(full, new Int32Rect((int)r.X, (int)r.Y, Math.Max(1, (int)r.Width), Math.Max(1, (int)r.Height)));
        var px = new byte[crop.PixelWidth * crop.PixelHeight * 4];
        crop.CopyPixels(px, crop.PixelWidth * 4, 0);
        LastCrop = crop;
        return px;
    }

    static BitmapSource? LastCrop;

    static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static void Save(byte[] _, string path)
    {
        if (LastCrop == null) return;
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(LastCrop));
        using var f = File.Create(path);
        enc.Save(f);
    }

    static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    static string Name(Control c)
    {
        string text = c switch
        {
            TextBox t => t.Text,
            ContentControl { Content: string s } => s,
            _ => "",
        };
        if (text.Length > 25) text = text[..25] + "...";
        return text.Length > 0 ? $"{c.GetType().Name} \"{text}\"" : c.GetType().Name;
    }
}
