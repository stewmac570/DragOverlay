using System;
using System.Windows;
using System.Windows.Controls;

namespace StewMac.Theme;

// A window already put together: the header band on top, the footer at the
// bottom, and the tool's content in between on the page background. Set the
// Header, Footer and Body, then call ApplyTitleBar for the mode.
public class BrandWindow : Window
{
    readonly DockPanel _root;
    readonly ContentControl _body;
    BrandHeader _header;
    FooterBar _footer;

    public BrandWindow()
    {
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _root = new DockPanel { LastChildFill = true };
        _root.SetResourceReference(Panel.BackgroundProperty, "PageBackgroundBrush");
        _header = new BrandHeader();
        DockPanel.SetDock(_header, Dock.Top);
        _root.Children.Add(_header);
        _footer = new FooterBar();
        DockPanel.SetDock(_footer, Dock.Bottom);
        _root.Children.Add(_footer);
        _body = new ContentControl { Focusable = false };
        _root.Children.Add(_body);
        Content = _root;
    }

    public BrandHeader Header
    {
        get => _header;
        set { Replace(_header, value); _header = value; }
    }

    public FooterBar Footer
    {
        get => _footer;
        set { Replace(_footer, value); _footer = value; }
    }

    public object Body
    {
        get => _body.Content;
        set => _body.Content = value;
    }

    // Paints the Windows title bar for the mode. Call again after a mode switch.
    public void ApplyTitleBar(bool dark) => DarkTitleBar.Apply(this, dark);

    void Replace(FrameworkElement old, FrameworkElement? @new)
    {
        if (@new == null) throw new ArgumentNullException(nameof(@new));
        var dock = DockPanel.GetDock(old);
        int i = _root.Children.IndexOf(old);
        DockPanel.SetDock(@new, dock);
        if (i >= 0) _root.Children[i] = @new;
        else _root.Children.Insert(Math.Max(0, _root.Children.Count - 1), @new);
    }
}
