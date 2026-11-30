using System;
using System.Windows;
using System.Windows.Controls;

namespace StewMac.Theme;

// The footer strip: status text on the left, and a right-aligned row of
// buttons 10 apart, on the card colour with a 1 px top line.
public class FooterBar : Border
{
    readonly TextBlock _status;
    readonly StackPanel _buttons;
    int _count;

    public FooterBar()
    {
        SetResourceReference(StyleProperty, "FooterStrip");

        var dock = new DockPanel();
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_buttons, Dock.Right);
        dock.Children.Add(_buttons);
        _status = Part.Text("StatusText", "");
        dock.Children.Add(_status);
        Child = dock;
    }

    public string Status
    {
        get => _status.Text;
        set => _status.Text = value ?? "";
    }

    // Adds a button to the right-hand row. Buttons sit 10 apart.
    public void AddButton(Button button)
    {
        if (button == null) throw new ArgumentNullException(nameof(button));
        button.Margin = new Thickness(_count == 0 ? 0 : 10, 0, 0, 0);
        _count++;
        _buttons.Children.Add(button);
    }
}
