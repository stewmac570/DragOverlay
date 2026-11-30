using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace StewMac.Theme;

// Small builders shared by the ready-made window parts. Everything is pulled
// from the theme by key, so the parts follow light and dark mode.
internal static class Part
{
    internal static T Styled<T>(string key) where T : FrameworkElement, new()
    {
        var e = new T();
        e.SetResourceReference(FrameworkElement.StyleProperty, key);
        return e;
    }

    internal static TextBlock Text(string key, string text)
    {
        var t = Styled<TextBlock>(key);
        t.Text = text;
        return t;
    }

    internal static Button Button(string key, string text)
    {
        var b = Styled<Button>(key);
        b.Content = text;
        return b;
    }

    // A line icon that takes the colour of whatever it is inside, so it
    // follows hover and disabled states.
    internal static Path Icon(string data)
    {
        var p = new Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        p.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("(TextElement.Foreground)")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self),
        });
        return p;
    }
}
