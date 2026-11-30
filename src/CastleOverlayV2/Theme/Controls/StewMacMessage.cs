using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StewMac.Theme;

// What kind of message this is. Info shows no mark. The other kinds draw the
// matching circle badge to the left of the title.
public enum MessageKind
{
    Info,
    Warning,
    Error,
    Success,
}

// A themed replacement for the stock Windows MessageBox, which stays plain
// white even in dark mode. Use StewMacMessage.Show instead of MessageBox.
// It is a Pattern B notice: fixed width, height from the content with a
// maximum, and the last button gold.
public static class StewMacMessage
{
    // Shows the message as a modal window and returns the label of the button
    // pressed, or null when it is closed with the close box. The last button
    // is the main gold one, Enter presses it, Escape presses the first button.
    // With no buttons given, the one button is Close.
    public static string? Show(Window? owner, string title, string message,
        MessageKind kind = MessageKind.Info, params string[] buttons)
    {
        string[] labels = buttons == null || buttons.Length == 0
            ? new[] { "Close" }
            : buttons;

        var win = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.CanMinimize,
            MaxHeight = 560,
            ShowInTaskbar = false,
            WindowStartupLocation = owner == null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
        };
        if (owner != null) win.Owner = owner;

        string? result = null;
        win.Content = BuildContent(title, message, kind, labels, label =>
        {
            result = label;
            win.Close();
        });
        ApplyTitleBar(win);
        win.ShowDialog();
        return result;
    }

    // The dialog's content: header band, message card and footer. The Show
    // window and the preview page both build from this, so the two stay in
    // step. The root is 520 wide, inside the 480 to 560 Pattern B range.
    public static FrameworkElement BuildContent(string title, string message,
        MessageKind kind, IReadOnlyList<string> buttons, Action<string>? onButton)
    {
        var root = new DockPanel { LastChildFill = true, Width = 520 };
        root.SetResourceReference(Panel.BackgroundProperty, "PageBackgroundBrush");

        // Header band: logo, divider, the mark (except for a plain notice),
        // then the title, closed by the pinstripe.
        var header = new StackPanel();
        var band = Styled<Border>("BrandBand");
        var bandRow = new StackPanel { Orientation = Orientation.Horizontal };
        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/stewmac-badge-128.png")),
            Height = 48,
            Margin = new Thickness(0, -6, 16, -6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        bandRow.Children.Add(logo);
        bandRow.Children.Add(Styled<Border>("BrandBandDivider"));
        if (kind != MessageKind.Info) bandRow.Children.Add(Mark(kind));
        var titleText = Styled<TextBlock>("BandTitleText");
        titleText.Text = title;
        titleText.VerticalAlignment = VerticalAlignment.Center;
        bandRow.Children.Add(titleText);
        band.Child = bandRow;
        header.Children.Add(band);
        header.Children.Add(Styled<Border>("LeadRule"));
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // Footer: the buttons, right aligned. The last one is gold and is the
        // Enter button, the first one is the Escape button.
        var foot = Styled<Border>("FooterStrip");
        var fg = new DockPanel { LastChildFill = false };
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < buttons.Count; i++)
        {
            string label = buttons[i];
            var b = MakeButton(i == buttons.Count - 1 ? "PrimaryButton" : "PlainButton", label);
            if (i > 0) b.Margin = new Thickness(10, 0, 0, 0);
            if (i == 0) b.IsCancel = true;
            if (i == buttons.Count - 1) b.IsDefault = true;
            b.Click += (_, _) => onButton?.Invoke(label);
            btnRow.Children.Add(b);
        }
        DockPanel.SetDock(btnRow, Dock.Right);
        fg.Children.Add(btnRow);
        foot.Child = fg;
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        // Body: the message, wrapped, in a compact card. A long message grows
        // the window up to the card's cap and then scrolls, so no text is cut
        // off.
        var body = new StackPanel { Margin = new Thickness(24, 18, 24, 14) };
        var card = Styled<Border>("CardCompact");
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 300,
        };
        var messageText = Styled<TextBlock>("TableCellText");
        messageText.Text = message;
        messageText.TextWrapping = TextWrapping.Wrap;
        scroller.Content = messageText;
        card.Child = scroller;
        body.Children.Add(card);
        root.Children.Add(body);

        return root;
    }

    static Border Mark(MessageKind kind)
    {
        var mark = Styled<Border>(kind switch
        {
            MessageKind.Warning => "CircleBadgeWarn",
            MessageKind.Error => "CircleBadgeFail",
            MessageKind.Success => "CircleBadgePass",
            _ => "CircleBadgeFail",
        });
        mark.VerticalAlignment = VerticalAlignment.Center;
        mark.Margin = new Thickness(0, 0, 12, 0);
        var glyph = Styled<TextBlock>("BadgeGlyphText");
        glyph.Text = kind == MessageKind.Success ? "✓" : "!";
        mark.Child = glyph;
        return mark;
    }

    static Button MakeButton(string key, string label)
    {
        var b = Styled<Button>(key);
        b.Content = label;
        return b;
    }

    static T Styled<T>(string key) where T : FrameworkElement, new()
    {
        var e = new T();
        e.SetResourceReference(FrameworkElement.StyleProperty, key);
        return e;
    }

    // The Windows title bar must match the theme too, so it never shows its
    // own light or accent colour above the header.
    static void ApplyTitleBar(Window w) => DarkTitleBar.Apply(w, IsDarkTheme());

    static bool IsDarkTheme()
    {
        if (Application.Current?.TryFindResource("PageBackgroundColor") is not Color c) return false;
        return c.R + c.G + c.B < 384;
    }
}
